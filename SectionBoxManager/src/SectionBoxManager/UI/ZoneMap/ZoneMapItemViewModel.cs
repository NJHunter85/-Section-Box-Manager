using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using SectionBoxManager.UI.ZoneNavigator;

namespace SectionBoxManager.UI.ZoneMap
{
    /// <summary>
    /// One rendered rectangle on the Zone Map. Wraps a
    /// <see cref="ZoneRowViewModel"/> from the list pane (source of truth)
    /// and projects its spatial data plus a colour-mode-aware
    /// <see cref="Brush"/>.
    ///
    /// The map uses real Revit coordinates - World* values are in feet.
    /// The control's <c>RenderTransform</c> handles the pixel mapping;
    /// items don't know anything about pixel space.
    /// </summary>
    public class ZoneMapItemViewModel : INotifyPropertyChanged
    {
        public ZoneRowViewModel Row { get; }

        public ZoneMapItemViewModel(ZoneRowViewModel row)
        {
            Row = row;
        }

        // -----------------------------------------------------------------
        // World-space geometry (feet)
        //
        // Note: for Canvas.Left/Top we want the UPPER-LEFT corner of the
        // rectangle in Revit world space, which corresponds to
        // (Min.X, Max.Y) because Revit +Y is north while Canvas +Y is
        // south. The Y-flip in MapTransform is applied separately.
        // -----------------------------------------------------------------

        public double WorldX      => Row.Model.Min?.X ?? 0;
        public double WorldYTop   => Row.Model.Max?.Y ?? 0; // top in Revit = higher Y
        public double WorldWidth  => (Row.Model.Max?.X ?? 0) - (Row.Model.Min?.X ?? 0);
        public double WorldDepth  => (Row.Model.Max?.Y ?? 0) - (Row.Model.Min?.Y ?? 0);

        /// <summary>
        /// Canvas Y coordinate for the top-left corner. Revit +Y is
        /// north, WPF Canvas +Y is south - so we negate. The control's
        /// RenderTransform handles scale and pan; no Y-flip there,
        /// just here on the position binding.
        /// </summary>
        public double CanvasTop   => -WorldYTop;

        /// <summary>Canvas X coordinate for the top-left corner (no flip).</summary>
        public double CanvasLeft  => WorldX;

        /// <summary>Non-degenerate bounding box guard - items that fail this are skipped.</summary>
        public bool IsRenderable => WorldWidth > 0.01 && WorldDepth > 0.01;

        // -----------------------------------------------------------------
        // Selection state (driven by the parent VM from NavigatorViewModel.SelectedZoneRow)
        // -----------------------------------------------------------------

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StrokeBrush));
                OnPropertyChanged(nameof(StrokeThickness));
            }
        }

        // -----------------------------------------------------------------
        // Tooltip + label projections (for XAML bindings)
        // -----------------------------------------------------------------

        public string Name => Row.Name;
        public string Level => Row.Level;
        public string StatusLabel => Row.StatusLabel;
        public int OpenClashCount => Row.OpenClashCount;

        public string TooltipText
        {
            get
            {
                string clashLine = Row.HasClashes
                    ? $"\nClashes: {Row.OpenClashCount} open / {Row.TotalClashCount} total"
                    : string.Empty;
                string ownerLine = !string.IsNullOrEmpty(Row.AssignedTo)
                    ? $"\nAssigned: {Row.AssignedTo}"
                    : string.Empty;
                return $"{Row.Name}\nLevel: {Row.Level}\nStatus: {Row.StatusLabel}"
                       + clashLine + ownerLine;
            }
        }

        // -----------------------------------------------------------------
        // Stroke derived from selection; fill is driven by a converter
        // that takes the parent VM's ColorMode + maxClashCount as inputs.
        // -----------------------------------------------------------------

        public Brush StrokeBrush => _isSelected
            ? System.Windows.Media.Brushes.DodgerBlue
            : System.Windows.Media.Brushes.DimGray;

        public double StrokeThickness => _isSelected ? 2.5 : 0.5;

        /// <summary>
        /// Fires <c>PropertyChanged</c> for the fill-binding target so
        /// the canvas recolours when the parent VM's ColorMode flips or
        /// when the underlying row's clash count changes.
        /// </summary>
        public void NotifyFillChanged()
        {
            OnPropertyChanged(nameof(Row));
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
