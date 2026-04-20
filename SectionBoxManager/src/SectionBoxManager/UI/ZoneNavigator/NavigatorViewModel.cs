using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SectionBoxManager.Models;
using SectionBoxManager.Services;

namespace SectionBoxManager.UI.ZoneNavigator
{
    /// <summary>
    /// Root view-model for the Zone Navigator dockable panel.
    /// Holds the list of presets loaded from Extensible Storage, the active
    /// preset, and a filtered/searchable view of its zones.
    ///
    /// All Revit API work is funnelled through
    /// <see cref="RevitEventHandler.Enqueue"/> because WPF runs on a
    /// different thread than the Revit API context.
    /// </summary>
    public class NavigatorViewModel : INotifyPropertyChanged
    {
        private readonly RevitEventHandler _revit;

        /// <summary>
        /// Dispatcher of the UI thread that owns <see cref="Presets"/> and
        /// <see cref="Zones"/>. Set by <see cref="App.OnStartup"/> right
        /// after the hosting <c>ZoneNavigatorControl</c> is constructed.
        ///
        /// Revit is a non-WPF (MFC) host, so <c>System.Windows.Application
        /// .Current</c> is null inside the addin - using it to locate a
        /// dispatcher silently no-ops and the panel never refreshes.
        /// The control's <c>Dispatcher</c> is the actual WPF message pump
        /// that drives the pane, so we marshal UI updates onto it.
        /// </summary>
        public Dispatcher UiDispatcher { get; set; }

        public ObservableCollection<ZonePreset> Presets { get; } = new();
        public ObservableCollection<ZoneRowViewModel> Zones { get; } = new();

        /// <summary>
        /// Clashes belonging to the currently-selected zone row, shown
        /// in the detail grid beneath the zone list. Rebuilt whenever
        /// <see cref="SelectedZoneRow"/> changes.
        /// </summary>
        public ObservableCollection<ClashRowViewModel> SelectedZoneClashes { get; } = new();

        /// <summary>
        /// Distinct level names available in the active preset, plus a
        /// leading "All levels" sentinel entry. Shared between the list
        /// pane's level-filter ComboBox and the map pane's level filter,
        /// so choosing a level in either place filters both surfaces.
        /// Rebuilt by <see cref="RebuildZoneRows"/>.
        /// </summary>
        public ObservableCollection<string> AvailableLevels { get; } = new();

        /// <summary>The sentinel entry that means "show every level".</summary>
        public const string AllLevelsLabel = "All levels";

        public ICollectionView ZonesView { get; }

        public RelayCommand RefreshCommand { get; }
        public RelayCommand OpenZoneCommand { get; }
        public RelayCommand SetStatusCommand { get; }
        public RelayCommand MarkClashesResolvedCommand { get; }
        public RelayCommand MarkClashesUnresolvedCommand { get; }
        public RelayCommand JumpToClashCommand { get; }

        public NavigatorViewModel(RevitEventHandler revit)
        {
            _revit = revit ?? throw new ArgumentNullException(nameof(revit));

            ZonesView = CollectionViewSource.GetDefaultView(Zones);
            ZonesView.Filter = FilterZone;

            RefreshCommand   = new RelayCommand(_ => Refresh());
            // Any zone with a valid bounding box can be navigated to -
            // HasView (a legacy per-zone-View3D check) is no longer required
            // because OpenZone retargets the shared working view instead.
            OpenZoneCommand  = new RelayCommand(OpenZone, p => p is ZoneRowViewModel);
            SetStatusCommand = new RelayCommand(SetStatus);
            MarkClashesResolvedCommand   = new RelayCommand(p => MarkClashes(p, true),
                                                            p => p is ZoneRowViewModel z && z.HasClashes);
            MarkClashesUnresolvedCommand = new RelayCommand(p => MarkClashes(p, false),
                                                            p => p is ZoneRowViewModel z && z.HasClashes);
            JumpToClashCommand = new RelayCommand(JumpToClash,
                                                  p => p is ClashRowViewModel c && c.Location != null);
        }

        // -----------------------------------------------------------------
        // Bindable state
        // -----------------------------------------------------------------

        private ZonePreset _activePreset;
        public ZonePreset ActivePreset
        {
            get => _activePreset;
            set
            {
                if (ReferenceEquals(_activePreset, value)) return;
                _activePreset = value;
                OnPropertyChanged();
                RebuildZoneRows();
                SelectedZoneRow = null; // drop stale clash detail selection
                OnPropertyChanged(nameof(CoverageSummary));
            }
        }

        private ZoneRowViewModel _selectedZoneRow;
        /// <summary>
        /// Two-way bound to the zone DataGrid's SelectedItem. When set,
        /// <see cref="SelectedZoneClashes"/> is rebuilt to show that
        /// zone's individual clashes in the detail grid below.
        /// </summary>
        public ZoneRowViewModel SelectedZoneRow
        {
            get => _selectedZoneRow;
            set
            {
                if (ReferenceEquals(_selectedZoneRow, value)) return;
                _selectedZoneRow = value;
                OnPropertyChanged();
                RebuildClashRows();
                OnPropertyChanged(nameof(SelectedZoneHeader));
            }
        }

        private string _selectedLevelFilter = AllLevelsLabel;
        /// <summary>
        /// Currently-selected entry in the level filter ComboBox.
        /// <c>AllLevelsLabel</c> (the default) means no filter.
        /// Drives both the list pane's <see cref="ZonesView"/> filter
        /// and the map pane's item rebuild.
        /// </summary>
        public string SelectedLevelFilter
        {
            get => _selectedLevelFilter;
            set
            {
                var next = string.IsNullOrEmpty(value) ? AllLevelsLabel : value;
                if (_selectedLevelFilter == next) return;
                _selectedLevelFilter = next;
                OnPropertyChanged();
                ZonesView?.Refresh();
            }
        }

        /// <summary>"Clashes in C.73.5 (8)" or similar; blank when no zone selected.</summary>
        public string SelectedZoneHeader
        {
            get
            {
                if (_selectedZoneRow == null) return "Select a zone to see its clashes";
                int n = _selectedZoneRow.TotalClashCount;
                if (n == 0) return $"{_selectedZoneRow.Name} has no clashes";
                int open = _selectedZoneRow.OpenClashCount;
                return $"Clashes in {_selectedZoneRow.Name}   ({open} open / {n} total)";
            }
        }

        private string _searchText;
        public string SearchText
        {
            get => _searchText;
            set
            {
                if (_searchText == value) return;
                _searchText = value;
                OnPropertyChanged();
                ZonesView.Refresh();
            }
        }

        private bool _isHeatmapMode;
        public bool IsHeatmapMode
        {
            get => _isHeatmapMode;
            set
            {
                if (_isHeatmapMode == value) return;
                _isHeatmapMode = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// Max open-clash count across the current preset's zones. Used by
        /// <see cref="ClashHeatmapBrushConverter"/> to normalize the
        /// per-row red gradient. Updated in <see cref="RebuildZoneRows"/>.
        /// </summary>
        private int _maxClashCount;
        public int MaxClashCount
        {
            get => _maxClashCount;
            private set
            {
                if (_maxClashCount == value) return;
                _maxClashCount = value;
                OnPropertyChanged();
            }
        }

        public string CoverageSummary
        {
            get
            {
                if (ActivePreset == null) return "No preset loaded.";
                var cov = ZoneRegistry.GetCoverage(ActivePreset);
                // Two-line summary: zones status + per-clash progress.
                // The clash line is what actually moves as users mark
                // individual clashes resolved during coordination.
                string zoneLine = $"{cov.TotalZones} zones   "
                     + $"Done {cov.Complete}   WIP {cov.InProgress}   To-do {cov.NotStarted}   "
                     + $"{cov.CoveragePercent:0}% zones complete";
                string clashLine = cov.TotalClashes > 0
                    ? $"Clashes: {cov.ResolvedClashes} of {cov.TotalClashes} resolved   "
                      + $"({cov.TotalOpenClashes} open)   {cov.ClashResolutionPercent:0}% resolved"
                    : "No clashes imported.";
                return zoneLine + "\n" + clashLine;
            }
        }

        // -----------------------------------------------------------------
        // Refresh: pull presets from storage on the Revit API thread
        // -----------------------------------------------------------------

        public void Refresh()
        {
            _revit.Enqueue(app =>
            {
                var doc = app.ActiveUIDocument?.Document;
                List<ZonePreset> loaded;
                try
                {
                    loaded = doc != null
                        ? ZoneRegistry.LoadAllPresets(doc)
                        : new List<ZonePreset>();
                }
                catch (Exception ex)
                {
                    TaskDialog.Show("SBM Navigator",
                        "Failed to load presets from Extensible Storage:\n" + ex.Message);
                    loaded = new List<ZonePreset>();
                }

                // Marshal back to the UI thread - ObservableCollection mutations
                // must happen on the dispatcher that owns the collection. See
                // the UiDispatcher property doc for why Application.Current is
                // unreliable in a Revit host.
                var dispatcher = UiDispatcher
                                 ?? System.Windows.Application.Current?.Dispatcher;
                if (dispatcher == null)
                {
                    // Last resort: update in place. If we're not on the UI
                    // thread this will throw, but at least the exception is
                    // visible rather than silent.
                    ApplyLoadedPresets(loaded);
                    return;
                }

                dispatcher.Invoke(() => ApplyLoadedPresets(loaded));
            });
        }

        private void ApplyLoadedPresets(List<ZonePreset> loaded)
        {
            Guid? previouslyActiveId = ActivePreset?.PresetId;

            Presets.Clear();
            foreach (var p in loaded) Presets.Add(p);

            ActivePreset = loaded.FirstOrDefault(p => p.PresetId == previouslyActiveId)
                           ?? loaded.FirstOrDefault();
        }

        private void RebuildZoneRows()
        {
            Zones.Clear();
            AvailableLevels.Clear();
            AvailableLevels.Add(AllLevelsLabel);

            if (ActivePreset == null)
            {
                MaxClashCount = 0;
                ZonesView.Refresh();
                OnPropertyChanged(nameof(AvailableLevels));
                return;
            }

            int max = 0;
            var levelsSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var z in ActivePreset.Zones)
            {
                var row = new ZoneRowViewModel(z, OnRowOwnerChanged);
                Zones.Add(row);
                if (row.OpenClashCount > max) max = row.OpenClashCount;
                if (!string.IsNullOrEmpty(row.Level) && levelsSeen.Add(row.Level))
                    AvailableLevels.Add(row.Level);
            }
            MaxClashCount = max;

            // If the previously-selected level is no longer in the preset,
            // snap back to "All levels" so the user isn't stuck on an
            // empty filter after a preset switch.
            if (!AvailableLevels.Contains(SelectedLevelFilter))
                SelectedLevelFilter = AllLevelsLabel;

            ZonesView.Refresh();
            OnPropertyChanged(nameof(AvailableLevels));
        }

        /// <summary>
        /// Populate <see cref="SelectedZoneClashes"/> from the currently
        /// selected zone's <c>Model.Clashes</c> collection. Called when
        /// <see cref="SelectedZoneRow"/> changes.
        /// </summary>
        private void RebuildClashRows()
        {
            SelectedZoneClashes.Clear();
            if (_selectedZoneRow?.Model?.Clashes == null) return;
            foreach (var c in _selectedZoneRow.Model.Clashes)
                SelectedZoneClashes.Add(new ClashRowViewModel(c, OnClashChanged));
        }

        /// <summary>
        /// Fired when a ClashRowViewModel's UserResolved or Notes
        /// changes via UI binding. Persists the preset to Extensible
        /// Storage and repaints the parent zone's clash counts + the
        /// coverage summary.
        /// </summary>
        private void OnClashChanged(ClashRowViewModel clashRow)
        {
            var preset = ActivePreset;
            if (preset == null) return;

            _revit.Enqueue(app =>
            {
                var doc = app.ActiveUIDocument?.Document;
                if (doc == null) return;

                using (var tx = new Transaction(doc, "SBM: Update Clash"))
                {
                    tx.Start();
                    ZoneRegistry.SavePreset(doc, preset);
                    tx.Commit();
                }

                var dispatcher = UiDispatcher
                                 ?? System.Windows.Application.Current?.Dispatcher;
                dispatcher?.Invoke(() =>
                {
                    _selectedZoneRow?.NotifyClashCountsChanged();
                    OnPropertyChanged(nameof(SelectedZoneHeader));
                    OnPropertyChanged(nameof(CoverageSummary));
                });
            });
        }

        /// <summary>
        /// Retarget the active 3D view (or the fallback working view)
        /// to a small box centred on a specific clash's XYZ location.
        /// Useful for zooming in from "this zone has 8 clashes" to
        /// "this specific clash, right here."
        /// </summary>
        private void JumpToClash(object parameter)
        {
            if (parameter is not ClashRowViewModel clashRow) return;
            var loc = clashRow.Location;
            if (loc == null) return;

            _revit.Enqueue(app =>
            {
                var uidoc = app.ActiveUIDocument;
                var doc = uidoc?.Document;
                if (doc == null) return;

                // Small focus box around the clash point. 5' each side
                // gives enough context to see the two clashing elements
                // without losing spatial reference.
                const double half = 5.0;
                var focusZone = new Models.Zone
                {
                    Name = "Clash Focus",
                    Min = new XYZ(loc.X - half, loc.Y - half, loc.Z - half),
                    Max = new XYZ(loc.X + half, loc.Y + half, loc.Z + half),
                };

                View3D targetView;
                if (uidoc.ActiveView is View3D active3D && !active3D.IsTemplate)
                {
                    targetView = active3D;
                }
                else
                {
                    using (var tx = new Transaction(doc, "SBM: Get Working View"))
                    {
                        tx.Start();
                        targetView = ViewFactory.GetOrCreateWorkingView(doc);
                        tx.Commit();
                    }
                    uidoc.ActiveView = targetView;
                }

                using (var tx = new Transaction(doc, "SBM: Jump to Clash"))
                {
                    tx.Start();
                    ViewFactory.ApplyZoneToView(targetView, focusZone);
                    tx.Commit();
                }

                var uiView = uidoc.GetOpenUIViews()
                    .FirstOrDefault(uv => uv.ViewId == targetView.Id);
                try { uiView?.ZoomToFit(); } catch { /* best effort */ }
            });
        }

        /// <summary>
        /// Called by <see cref="ZoneRowViewModel"/> after its <c>AssignedTo</c>
        /// setter commits a new value — queues a transaction to persist the
        /// preset back to Extensible Storage.
        /// </summary>
        private void OnRowOwnerChanged(ZoneRowViewModel row)
        {
            var preset = ActivePreset;
            if (preset == null) return;

            _revit.Enqueue(app =>
            {
                var doc = app.ActiveUIDocument?.Document;
                if (doc == null) return;

                using (var tx = new Transaction(doc, "SBM: Update Zone Owner"))
                {
                    tx.Start();
                    ZoneRegistry.SavePreset(doc, preset);
                    tx.Commit();
                }
            });
        }

        private bool FilterZone(object item)
        {
            if (item is not ZoneRowViewModel z) return false;

            // Level filter - applied before the text search.
            if (!string.IsNullOrEmpty(_selectedLevelFilter)
                && _selectedLevelFilter != AllLevelsLabel
                && !string.Equals(z.Level, _selectedLevelFilter, StringComparison.OrdinalIgnoreCase))
                return false;

            if (string.IsNullOrWhiteSpace(_searchText)) return true;
            string q = _searchText.Trim();
            return (z.Name?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                || (z.Level?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                || (z.StatusLabel?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                || (z.AssignedTo?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                || (z.DisciplineTooltip?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // -----------------------------------------------------------------
        // Commands — all go through RevitEventHandler
        // -----------------------------------------------------------------

        private void OpenZone(object parameter)
        {
            if (parameter is not ZoneRowViewModel row) return;
            var zone = row.Model;
            if (zone == null) return;

            _revit.Enqueue(app =>
            {
                var uidoc = app.ActiveUIDocument;
                var doc = uidoc?.Document;
                if (doc == null) return;

                // Legacy path: the zone was imported from a user-authored
                // view via ImportExistingViewsCommand and owns a specific
                // ViewId. Navigate to that view directly.
                if (zone.ViewId != null && zone.ViewId != ElementId.InvalidElementId)
                {
                    if (doc.GetElement(zone.ViewId) is View3D existing)
                    {
                        uidoc.ActiveView = existing;
                        ZoomToFit(uidoc, existing);
                        return;
                    }
                    // ViewId present but the element is gone (user deleted
                    // it, or cleanup ran) - fall through below.
                }

                // Preferred: if the user is already in a 3D view, retarget
                // that view in place. Respects their chosen view template,
                // visual style, visibility filters, and camera orientation -
                // side-steps most "my working view looks wrong" gotchas.
                if (uidoc.ActiveView is View3D activeView3D && !activeView3D.IsTemplate)
                {
                    using (var tx = new Transaction(doc, "SBM: Retarget View to Zone"))
                    {
                        tx.Start();
                        ViewFactory.ApplyZoneToView(activeView3D, zone);
                        tx.Commit();
                    }
                    ZoomToFit(uidoc, activeView3D);
                    return;
                }

                // Fallback: user is in a plan/schedule/elevation. Jump to
                // the shared SBM working view and retarget it.
                View3D workingView;
                using (var tx = new Transaction(doc, "SBM: Open Zone"))
                {
                    tx.Start();
                    workingView = ViewFactory.GetWorkingViewForZone(doc, zone);
                    tx.Commit();
                }
                uidoc.ActiveView = workingView;
                ZoomToFit(uidoc, workingView);
            });
        }

        /// <summary>
        /// Reframe the view's camera so the section box fills the UIView.
        /// Revit's default isometric camera stays put when you call
        /// <c>SetSectionBox</c>, so without this the view is correctly
        /// clipped but may be showing empty sky from the wrong angle.
        /// </summary>
        private static void ZoomToFit(UIDocument uidoc, Autodesk.Revit.DB.View view)
        {
            if (uidoc == null || view == null) return;
            try
            {
                var uiView = uidoc.GetOpenUIViews()
                    .FirstOrDefault(uv => uv.ViewId == view.Id);
                uiView?.ZoomToFit();
            }
            catch
            {
                // ZoomToFit is a best-effort polish step; don't let it
                // break the navigation action if Revit refuses it (e.g.
                // the view just activated and its UIView isn't quite
                // materialised yet on this API tick).
            }
        }

        /// <summary>
        /// Bulk-mark every clash in the supplied zone as user-resolved
        /// (or unresolved). Persists the preset via Extensible Storage
        /// and refreshes the row so OpenClashCount and CoverageSummary
        /// repaint. Stamps ResolvedAt / ResolvedBy only when marking
        /// resolved; keeps the audit trail on unmark (set false but
        /// don't wipe who set it true previously).
        /// </summary>
        private void MarkClashes(object parameter, bool resolved)
        {
            if (parameter is not ZoneRowViewModel row) return;
            var zone = row.Model;
            if (zone == null || zone.Clashes == null || zone.Clashes.Count == 0) return;

            var preset = ActivePreset;
            if (preset == null) return;

            DateTime now = DateTime.UtcNow;
            _revit.Enqueue(app =>
            {
                var doc = app.ActiveUIDocument?.Document;
                if (doc == null) return;

                string user = app.Application?.Username ?? Environment.UserName;

                foreach (var c in zone.Clashes)
                {
                    c.UserResolved = resolved;
                    if (resolved)
                    {
                        c.ResolvedAt = now;
                        c.ResolvedBy = user;
                    }
                    // On unmark, leave ResolvedAt/By in place as an audit
                    // trail of the most recent resolution. UserResolved=false
                    // is the authoritative "open again" signal.
                }

                using (var tx = new Transaction(doc, resolved
                    ? "SBM: Mark Zone Clashes Resolved"
                    : "SBM: Mark Zone Clashes Unresolved"))
                {
                    tx.Start();
                    ZoneRegistry.SavePreset(doc, preset);
                    tx.Commit();
                }

                // Nudge the UI to repaint per-row clash counts and the
                // coverage summary. Has to run on the UI dispatcher.
                var dispatcher = UiDispatcher
                                 ?? System.Windows.Application.Current?.Dispatcher;
                dispatcher?.Invoke(() =>
                {
                    row.NotifyClashCountsChanged();
                    OnPropertyChanged(nameof(CoverageSummary));
                });
            });
        }

        private void SetStatus(object parameter)
        {
            // Expect a Tuple<ZoneRowViewModel, ZoneStatus> from the XAML menu click.
            if (parameter is not Tuple<ZoneRowViewModel, ZoneStatus> pair) return;
            var row = pair.Item1;
            var newStatus = pair.Item2;
            if (row.Status == newStatus) return;

            row.Status = newStatus;
            OnPropertyChanged(nameof(CoverageSummary));

            // Persist the change back to Extensible Storage.
            var preset = ActivePreset;
            if (preset == null) return;

            _revit.Enqueue(app =>
            {
                var doc = app.ActiveUIDocument?.Document;
                if (doc == null) return;

                using (var tx = new Transaction(doc, "SBM: Update Zone Status"))
                {
                    tx.Start();
                    ZoneRegistry.SavePreset(doc, preset);
                    tx.Commit();
                }
            });
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
