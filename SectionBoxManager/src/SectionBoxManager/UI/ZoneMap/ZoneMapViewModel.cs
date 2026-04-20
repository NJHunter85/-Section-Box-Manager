using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using SectionBoxManager.Models;
using SectionBoxManager.Services;
using SectionBoxManager.UI.ZoneNavigator;

namespace SectionBoxManager.UI.ZoneMap
{
    /// <summary>
    /// View-model for the Zone Map dockable pane.
    ///
    /// Does NOT own zone data - it composes over the list pane's
    /// <see cref="NavigatorViewModel"/> (the process-wide singleton on
    /// <c>App.NavigatorViewModel</c>). Subscribes to its
    /// <c>Zones.CollectionChanged</c> and <c>PropertyChanged</c> events so
    /// the map rebuilds its items when the preset changes, the level
    /// filter changes, or the user selects a zone from either surface.
    ///
    /// Map-local state: <see cref="SelectedColorMode"/>, the map items
    /// collection, and the <see cref="Transform"/>. Everything else is
    /// shared via the navigator VM.
    /// </summary>
    public class ZoneMapViewModel : INotifyPropertyChanged
    {
        private readonly NavigatorViewModel _navigator;

        public ObservableCollection<ZoneMapItemViewModel> MapItems { get; } = new();

        public MapTransform Transform { get; } = new();

        public NavigatorViewModel Navigator => _navigator;

        /// <summary>
        /// Bounds of the model's native geometry, in Revit world coords
        /// (feet). Rendered as a dim backdrop on the map so zones
        /// floating in empty space are immediately visible. Null if
        /// the active preset pre-dates the outline feature or the
        /// document has no sampled geometry.
        /// </summary>
        public ModelOutlineViewModel ModelOutline { get; private set; }
        public bool HasModelOutline => ModelOutline != null && ModelOutline.IsRenderable;

        public Array ColorModes => Enum.GetValues(typeof(ColorMode));

        private ColorMode _selectedColorMode = ColorMode.ClashHeatmap;
        public ColorMode SelectedColorMode
        {
            get => _selectedColorMode;
            set
            {
                if (_selectedColorMode == value) return;
                _selectedColorMode = value;
                OnPropertyChanged();
                // Notify every item so their Fill MultiBinding re-evaluates.
                foreach (var it in MapItems) it.NotifyFillChanged();
            }
        }

        /// <summary>True until the control has measured its viewport and
        /// fit-to-extents has run for the first time. Keeps subsequent
        /// size changes from stomping the user's pan/zoom.</summary>
        public bool NeedsInitialFit { get; set; } = true;

        public ZoneMapViewModel(NavigatorViewModel navigator)
        {
            _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));

            // Subscribe to upstream changes.
            _navigator.Zones.CollectionChanged += OnNavigatorZonesChanged;
            _navigator.PropertyChanged += OnNavigatorPropertyChanged;

            RefreshModelOutline();
            RebuildMapItems();
        }

        /// <summary>
        /// Pull the model-geometry bounds off the navigator's active
        /// preset and rebuild <see cref="ModelOutline"/>. Called when
        /// the preset is loaded or swapped.
        ///
        /// Presets created by Generate Preset snapshot <c>ModelBoundsMin
        /// /Max</c> at generation time — we use those directly. Older
        /// presets (pre-outline) have null bounds; we fall back to an
        /// on-demand computation against the current document so the
        /// backdrop still renders without forcing a regenerate.
        /// </summary>
        private void RefreshModelOutline()
        {
            var preset = _navigator.ActivePreset;
            if (preset == null)
            {
                SetOutline(null);
                return;
            }

            if (preset.ModelBoundsMin != null && preset.ModelBoundsMax != null)
            {
                SetOutline(new ModelOutlineViewModel(preset.ModelBoundsMin, preset.ModelBoundsMax));
                return;
            }

            // Pre-outline preset — compute extents on the API thread and
            // marshal the result back to the UI dispatcher. Cache the
            // result onto the preset object (in-memory only; not
            // persisted unless the user re-saves) so we don't recompute
            // every time the user toggles levels or reshuffles zones.
            SetOutline(null); // clear while we wait
            var revit = App.RevitEvent;
            var dispatcher = _navigator.UiDispatcher;
            if (revit == null || dispatcher == null) return;

            var presetSnapshot = preset;
            revit.Enqueue(app =>
            {
                var doc = app.ActiveUIDocument?.Document;
                if (doc == null) return;

                var (min, max) = ModelExtentsService.Compute(doc);
                if (min == null || max == null) return;

                dispatcher.Invoke(() =>
                {
                    if (!ReferenceEquals(presetSnapshot, _navigator.ActivePreset)) return;
                    presetSnapshot.ModelBoundsMin = min;
                    presetSnapshot.ModelBoundsMax = max;
                    SetOutline(new ModelOutlineViewModel(min, max));
                    NeedsInitialFit = true;
                    OnPropertyChanged(nameof(NeedsInitialFit));
                });
            });
        }

        private void SetOutline(ModelOutlineViewModel outline)
        {
            ModelOutline = outline;
            OnPropertyChanged(nameof(ModelOutline));
            OnPropertyChanged(nameof(HasModelOutline));
        }

        // -----------------------------------------------------------------
        // Event handlers - keep map in sync with the list
        // -----------------------------------------------------------------

        private void OnNavigatorZonesChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            // Handle each CollectionChanged action incrementally. The
            // navigator populates Zones one .Add() at a time inside
            // RebuildZoneRows, so a naive "full rebuild on every event"
            // is O(N^2) on preset load - each Add triggered a rebuild
            // that iterated every zone already in the list. That
            // manifested as "Generate Preset hangs" once the preset
            // crossed a few hundred zones.
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Reset:
                    // Zones.Clear() - full reset (typically immediately
                    // followed by a burst of Adds for the new preset's
                    // rows). Clear the map and mark for re-fit; the
                    // subsequent Adds append incrementally below.
                    RebuildMapItems();
                    NeedsInitialFit = true;
                    OnPropertyChanged(nameof(NeedsInitialFit));
                    break;

                case NotifyCollectionChangedAction.Add:
                    if (e.NewItems != null)
                        foreach (var o in e.NewItems)
                            if (o is ZoneRowViewModel row) TryAppendItem(row);
                    break;

                case NotifyCollectionChangedAction.Remove:
                    if (e.OldItems != null)
                        foreach (var o in e.OldItems)
                            if (o is ZoneRowViewModel row) RemoveItemByRow(row);
                    break;

                case NotifyCollectionChangedAction.Replace:
                    if (e.OldItems != null)
                        foreach (var o in e.OldItems)
                            if (o is ZoneRowViewModel row) RemoveItemByRow(row);
                    if (e.NewItems != null)
                        foreach (var o in e.NewItems)
                            if (o is ZoneRowViewModel row) TryAppendItem(row);
                    break;

                // Move doesn't change which zones are visible - no-op.
                default:
                    break;
            }
        }

        /// <summary>
        /// Append one map item for the supplied row if the level filter
        /// allows it and the row's bounds are non-degenerate. Returns
        /// false when the row is filtered out or not renderable.
        /// </summary>
        private bool TryAppendItem(ZoneRowViewModel row)
        {
            if (row == null) return false;

            string levelFilter = _navigator.SelectedLevelFilter;
            bool filterActive = !string.IsNullOrEmpty(levelFilter)
                                && levelFilter != NavigatorViewModel.AllLevelsLabel;
            if (filterActive
                && !string.Equals(row.Level, levelFilter, StringComparison.OrdinalIgnoreCase))
                return false;

            var item = new ZoneMapItemViewModel(row);
            if (!item.IsRenderable) return false;

            MapItems.Add(item);
            if (_navigator.SelectedZoneRow != null
                && ReferenceEquals(_navigator.SelectedZoneRow, row))
                item.IsSelected = true;
            return true;
        }

        private void RemoveItemByRow(ZoneRowViewModel row)
        {
            if (row == null) return;
            for (int i = 0; i < MapItems.Count; i++)
            {
                if (ReferenceEquals(MapItems[i].Row, row))
                {
                    MapItems.RemoveAt(i);
                    return;
                }
            }
        }

        private void OnNavigatorPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(NavigatorViewModel.SelectedLevelFilter):
                    RebuildMapItems();
                    NeedsInitialFit = true;
                    OnPropertyChanged(nameof(NeedsInitialFit));
                    break;

                case nameof(NavigatorViewModel.SelectedZoneRow):
                    SyncSelection();
                    break;

                case nameof(NavigatorViewModel.MaxClashCount):
                    // Heatmap normalisation factor changed - recolour.
                    foreach (var it in MapItems) it.NotifyFillChanged();
                    OnPropertyChanged(nameof(MaxClashCount));
                    break;

                case nameof(NavigatorViewModel.ActivePreset):
                    // Different preset selected - outline may have
                    // changed. Re-fit so the new outline + zones frame
                    // together on next viewport size change.
                    RefreshModelOutline();
                    NeedsInitialFit = true;
                    OnPropertyChanged(nameof(NeedsInitialFit));
                    break;
            }
        }

        /// <summary>Surfaces <c>NavigatorViewModel.MaxClashCount</c> for the fill binding's third input.</summary>
        public int MaxClashCount => _navigator.MaxClashCount;

        // -----------------------------------------------------------------
        // Items rebuild (respects the shared level filter)
        // -----------------------------------------------------------------

        private void RebuildMapItems()
        {
            MapItems.Clear();

            string levelFilter = _navigator.SelectedLevelFilter;
            bool filterActive = !string.IsNullOrEmpty(levelFilter)
                                && levelFilter != NavigatorViewModel.AllLevelsLabel;

            foreach (var row in _navigator.Zones)
            {
                if (filterActive
                    && !string.Equals(row.Level, levelFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                var item = new ZoneMapItemViewModel(row);
                if (!item.IsRenderable) continue;
                MapItems.Add(item);
            }

            SyncSelection();
        }

        private void SyncSelection()
        {
            var sel = _navigator.SelectedZoneRow;
            foreach (var it in MapItems)
                it.IsSelected = sel != null && ReferenceEquals(it.Row, sel);
        }

        // -----------------------------------------------------------------
        // Click routing - single-click = select, double-click = open
        // -----------------------------------------------------------------

        public void HandleItemClick(ZoneMapItemViewModel item)
        {
            if (item == null) return;
            _navigator.SelectedZoneRow = item.Row;
        }

        public void HandleItemDoubleClick(ZoneMapItemViewModel item)
        {
            if (item == null) return;
            _navigator.SelectedZoneRow = item.Row;
            if (_navigator.OpenZoneCommand.CanExecute(item.Row))
                _navigator.OpenZoneCommand.Execute(item.Row);
        }

        // -----------------------------------------------------------------
        // Fit-to-extents bounds
        // -----------------------------------------------------------------

        /// <summary>
        /// Returns the axis-aligned world bounding rect of every
        /// currently-visible map item. Used to fit-to-extents on first
        /// render and whenever the user hits <c>F</c>.
        /// </summary>
        public System.Windows.Rect ComputeWorldBounds()
        {
            double minX = double.PositiveInfinity;
            double minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity;
            double maxY = double.NegativeInfinity;

            foreach (var item in MapItems)
            {
                var row = item.Row.Model;
                if (row.Min == null || row.Max == null) continue;
                if (row.Min.X < minX) minX = row.Min.X;
                if (row.Min.Y < minY) minY = row.Min.Y;
                if (row.Max.X > maxX) maxX = row.Max.X;
                if (row.Max.Y > maxY) maxY = row.Max.Y;
            }

            // Include the model outline so fit-to-extents keeps both
            // the building and the (possibly far-offset) zone rectangles
            // in frame. That is exactly the view the user needs to see
            // when diagnosing a coordinate-mismatch preset.
            if (ModelOutline != null && ModelOutline.IsRenderable)
            {
                if (ModelOutline.Min.X < minX) minX = ModelOutline.Min.X;
                if (ModelOutline.Min.Y < minY) minY = ModelOutline.Min.Y;
                if (ModelOutline.Max.X > maxX) maxX = ModelOutline.Max.X;
                if (ModelOutline.Max.Y > maxY) maxY = ModelOutline.Max.Y;
            }

            if (double.IsInfinity(minX)) return System.Windows.Rect.Empty;
            return new System.Windows.Rect(minX, minY, maxX - minX, maxY - minY);
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
