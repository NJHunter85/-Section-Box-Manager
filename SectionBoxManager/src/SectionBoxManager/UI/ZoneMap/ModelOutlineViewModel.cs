using Autodesk.Revit.DB;

namespace SectionBoxManager.UI.ZoneMap
{
    /// <summary>
    /// One-off rectangle view-model for the model-geometry backdrop on
    /// the Zone Map. Mirrors the coordinate conventions used by
    /// <see cref="ZoneMapItemViewModel"/> so it sits in the same
    /// Canvas coordinate system as the zone rectangles (Y flipped to
    /// match WPF Canvas +Y down).
    /// </summary>
    public class ModelOutlineViewModel
    {
        public ModelOutlineViewModel(XYZ min, XYZ max)
        {
            Min = min;
            Max = max;
        }

        public XYZ Min { get; }
        public XYZ Max { get; }

        public double WorldX     => Min?.X ?? 0;
        public double WorldYTop  => Max?.Y ?? 0;
        public double WorldWidth => (Max?.X ?? 0) - (Min?.X ?? 0);
        public double WorldDepth => (Max?.Y ?? 0) - (Min?.Y ?? 0);

        /// <summary>Canvas Y of the top-left corner. +Y flip matches <see cref="ZoneMapItemViewModel"/>.</summary>
        public double CanvasTop  => -WorldYTop;
        public double CanvasLeft => WorldX;

        public bool IsRenderable => WorldWidth > 0.01 && WorldDepth > 0.01;
    }
}
