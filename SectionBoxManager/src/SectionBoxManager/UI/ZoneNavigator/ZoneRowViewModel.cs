using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Autodesk.Revit.DB;
using SectionBoxManager.Models;

namespace SectionBoxManager.UI.ZoneNavigator
{
    /// <summary>
    /// View-model wrapper around a <see cref="Zone"/> for DataGrid binding.
    /// Changes to <see cref="Status"/> mutate the model and rely on the
    /// <c>SetStatusCommand</c> on <see cref="NavigatorViewModel"/> for save.
    /// Changes to <see cref="AssignedTo"/> happen inline via the DataGrid
    /// edit binding and trigger the <c>onOwnerChanged</c> callback supplied
    /// at construction, which queues the save on the API thread.
    /// </summary>
    public class ZoneRowViewModel : INotifyPropertyChanged
    {
        public Zone Model { get; }

        private readonly Action<ZoneRowViewModel> _onOwnerChanged;

        public ZoneRowViewModel(Zone zone, Action<ZoneRowViewModel> onOwnerChanged = null)
        {
            Model = zone;
            _onOwnerChanged = onOwnerChanged;
        }

        public string Name => Model.Name;
        public string Level => Model.BottomLevelName;
        public ElementId ViewId => Model.ViewId;
        public bool HasView => ViewId != null && ViewId != ElementId.InvalidElementId;

        public int OpenClashCount
        {
            get
            {
                int n = 0;
                foreach (var c in Model.Clashes)
                    if (!c.IsResolved && !c.UserResolved) n++;
                return n;
            }
        }

        /// <summary>Total clashes in this zone (resolved + open).</summary>
        public int TotalClashCount => Model.Clashes?.Count ?? 0;

        /// <summary>Clashes marked resolved by Navisworks or the user.</summary>
        public int ResolvedClashCount => TotalClashCount - OpenClashCount;

        /// <summary>True if the zone has at least one clash.</summary>
        public bool HasClashes => TotalClashCount > 0;

        /// <summary>True if the zone has at least one still-open clash.</summary>
        public bool HasOpenClashes => OpenClashCount > 0;

        /// <summary>
        /// Compact display of the per-discipline clash counts, e.g.
        /// "M3 E2 P1". Produced from <see cref="Zone.DisciplineStatuses"/>
        /// which <see cref="Services.ClashImport.ClashAssignmentService"/>
        /// populates at import time. Empty string when there's nothing.
        /// </summary>
        public string DisciplineSummary
        {
            get
            {
                if (Model.DisciplineStatuses == null || Model.DisciplineStatuses.Count == 0)
                    return string.Empty;

                var sb = new System.Text.StringBuilder();
                foreach (var d in Model.DisciplineStatuses)
                {
                    if (d.ClashCount <= 0) continue;
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append(ShortCode(d.Discipline)).Append(d.ClashCount);
                }
                return sb.ToString();
            }
        }

        /// <summary>
        /// Full per-discipline breakdown as a tooltip, e.g.
        /// "Mechanical: 3\nElectrical: 2\nPlumbing: 1".
        /// </summary>
        public string DisciplineTooltip
        {
            get
            {
                if (Model.DisciplineStatuses == null || Model.DisciplineStatuses.Count == 0)
                    return null;

                var sb = new System.Text.StringBuilder();
                foreach (var d in Model.DisciplineStatuses)
                {
                    if (d.ClashCount <= 0) continue;
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(d.Discipline).Append(": ").Append(d.ClashCount);
                }
                return sb.Length == 0 ? null : sb.ToString();
            }
        }

        private static string ShortCode(string discipline) => discipline switch
        {
            "Mechanical"      => "M",
            "Electrical"      => "E",
            "Plumbing"        => "P",
            "Fire Protection" => "FP",
            "Structural"      => "S",
            "Architectural"   => "A",
            _                 => "?",
        };

        public ZoneStatus Status
        {
            get => Model.Status;
            set
            {
                if (Model.Status == value) return;
                Model.Status = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusLabel));
            }
        }

        public string StatusLabel => Model.Status switch
        {
            ZoneStatus.NotStarted => "Not started",
            ZoneStatus.InProgress => "In progress",
            ZoneStatus.Complete   => "Complete",
            ZoneStatus.Approved   => "Approved",
            _ => Model.Status.ToString()
        };

        public string AssignedTo
        {
            get => Model.AssignedTo;
            set
            {
                var next = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                if (Model.AssignedTo == next) return;
                Model.AssignedTo = next;
                OnPropertyChanged();
                _onOwnerChanged?.Invoke(this);
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        /// <summary>
        /// Raise PropertyChanged for every clash-count-derived property,
        /// so the Clashes column and heatmap shading repaint after the
        /// underlying Zone.Clashes list mutates (e.g. bulk-mark).
        /// </summary>
        public void NotifyClashCountsChanged()
        {
            OnPropertyChanged(nameof(OpenClashCount));
            OnPropertyChanged(nameof(ResolvedClashCount));
            OnPropertyChanged(nameof(TotalClashCount));
            OnPropertyChanged(nameof(HasClashes));
            OnPropertyChanged(nameof(HasOpenClashes));
            OnPropertyChanged(nameof(DisciplineSummary));
            OnPropertyChanged(nameof(DisciplineTooltip));
        }
    }
}
