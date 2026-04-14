using System.Collections.Generic;
using SectionBoxManager.Models;

namespace SectionBoxManager.Services.ClashImport
{
    /// <summary>
    /// Parses a clash report file into <see cref="ClashRecord"/> values.
    /// Implementations convert source coordinates to Revit internal units
    /// (feet) using the supplied <see cref="ImportOptions"/>.
    /// </summary>
    public interface IClashImporter
    {
        List<ClashRecord> Import(string path, ImportOptions options);
    }
}
