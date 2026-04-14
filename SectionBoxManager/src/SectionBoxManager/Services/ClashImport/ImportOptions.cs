using Autodesk.Revit.DB;

namespace SectionBoxManager.Services.ClashImport
{
    /// <summary>
    /// Coordinate units found in clash reports. Revit internal is feet.
    /// </summary>
    public enum ClashSourceUnit
    {
        Feet,
        Inches,
        Millimeters,
        Meters,
    }

    /// <summary>
    /// Inputs for a clash import run. Importers translate raw source
    /// coordinates to Revit's internal units (feet) using these values.
    /// </summary>
    public class ImportOptions
    {
        public ClashSourceUnit SourceUnit { get; set; } = ClashSourceUnit.Feet;

        /// <summary>
        /// Optional XYZ offset applied after unit conversion. Useful when
        /// the clash report uses a different base point than the Revit
        /// project. Defaults to (0,0,0) — no translation.
        /// </summary>
        public XYZ Offset { get; set; } = new XYZ(0, 0, 0);

        /// <summary>
        /// Convert a single scalar to feet.
        /// </summary>
        public double ToInternalUnits(double raw) => SourceUnit switch
        {
            ClashSourceUnit.Feet        => raw,
            ClashSourceUnit.Inches      => raw / 12.0,
            ClashSourceUnit.Millimeters => raw / 304.8,
            ClashSourceUnit.Meters      => raw * 3.28083989501312,
            _                           => raw,
        };

        /// <summary>
        /// Convert a raw (x,y,z) triple from the source to a Revit XYZ in
        /// feet, applying the configured offset.
        /// </summary>
        public XYZ ConvertPoint(double x, double y, double z) => new XYZ(
            ToInternalUnits(x) + (Offset?.X ?? 0),
            ToInternalUnits(y) + (Offset?.Y ?? 0),
            ToInternalUnits(z) + (Offset?.Z ?? 0));
    }
}
