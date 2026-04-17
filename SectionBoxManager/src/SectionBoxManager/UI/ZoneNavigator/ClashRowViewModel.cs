using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Autodesk.Revit.DB;
using SectionBoxManager.Models;

namespace SectionBoxManager.UI.ZoneNavigator
{
    /// <summary>
    /// View-model wrapper around a <see cref="ClashRecord"/> for
    /// binding to the per-clash detail grid beneath the zone list.
    /// Two-way binds <see cref="UserResolved"/> and <see cref="Notes"/>
    /// and fires <c>onChanged</c> so the parent
    /// <see cref="NavigatorViewModel"/> can persist to Extensible
    /// Storage and nudge clash-count repaints on the owning zone row.
    /// </summary>
    public class ClashRowViewModel : INotifyPropertyChanged
    {
        public ClashRecord Model { get; }
        private readonly Action<ClashRowViewModel> _onChanged;

        public ClashRowViewModel(ClashRecord model, Action<ClashRowViewModel> onChanged = null)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            _onChanged = onChanged;
        }

        /// <summary>
        /// User's own resolution mark. Two-way bound to the checkbox
        /// in the clash detail grid. Stamps <c>ResolvedAt</c> /
        /// <c>ResolvedBy</c> when flipped to true; preserves the last
        /// known values on unmark (audit trail).
        /// </summary>
        public bool UserResolved
        {
            get => Model.UserResolved;
            set
            {
                if (Model.UserResolved == value) return;
                Model.UserResolved = value;
                if (value)
                {
                    Model.ResolvedAt = DateTime.UtcNow;
                    Model.ResolvedBy = Environment.UserName;
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(ResolvedAtDisplay));
                OnPropertyChanged(nameof(ResolvedBy));
                _onChanged?.Invoke(this);
            }
        }

        /// <summary>Free-form user note, two-way bound.</summary>
        public string Notes
        {
            get => Model.Notes;
            set
            {
                var next = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                if (Model.Notes == next) return;
                Model.Notes = next;
                OnPropertyChanged();
                _onChanged?.Invoke(this);
            }
        }

        // -----------------------------------------------------------------
        // Read-only projections for columns and tooltips
        // -----------------------------------------------------------------

        public string Id            => Model.Id;
        public string Description   => Model.Description;
        public string TestName      => Model.TestName;
        public string GridLocation  => Model.GridLocation;
        public string SourceElement => Model.SourceElement;
        public string TargetElement => Model.TargetElement;
        public string Severity      => Model.Severity;
        public bool   IsResolvedByNavisworks => Model.IsResolved;
        public string ResolvedBy    => Model.ResolvedBy;
        public XYZ    Location      => Model.Location;

        /// <summary>"2026-04-17 14:33" or blank when never resolved.</summary>
        public string ResolvedAtDisplay => Model.ResolvedAt.HasValue
            ? Model.ResolvedAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : string.Empty;

        /// <summary>
        /// Compact label for the grid: prefer description, fall back to
        /// "Source v Target" if description is just the auto clash name.
        /// </summary>
        public string DisplayLabel
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Model.Description)
                    && !Model.Description.StartsWith("Clash", StringComparison.OrdinalIgnoreCase))
                    return Model.Description;
                if (!string.IsNullOrWhiteSpace(Model.SourceElement)
                    || !string.IsNullOrWhiteSpace(Model.TargetElement))
                    return $"{Model.SourceElement ?? "?"}  vs  {Model.TargetElement ?? "?"}";
                return Model.Id ?? "(unnamed clash)";
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
