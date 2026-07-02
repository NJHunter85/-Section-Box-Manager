using System.Collections.Generic;
using SectionBoxManager.Models;

namespace SectionBoxManager.Services.ClashImport
{
    /// <summary>
    /// Parses a clash report file into <see cref="ClashRecord"/> values.
    /// Implementations convert source coordinates to Revit internal units
    /// (feet) using the supplied <see cref="ImportOptions"/>, and record
    /// anything they had to skip in <see cref="Diagnostics"/> so the
    /// command can surface it instead of failing silently.
    /// </summary>
    public interface IClashImporter
    {
        List<ClashRecord> Import(string path, ImportOptions options);

        /// <summary>
        /// Diagnostics from the most recent <see cref="Import"/> run:
        /// how many rows/nodes were skipped and why. Never null.
        /// </summary>
        ImportDiagnostics Diagnostics { get; }
    }

    /// <summary>
    /// What an importer had to skip (and why) during a single run. Reasons
    /// are also written to the addin log; this object exists so the import
    /// command can tell the user "N rows skipped — see the log" instead of
    /// quietly dropping data.
    /// </summary>
    public class ImportDiagnostics
    {
        /// <summary>Rows / clash nodes dropped because they couldn't be parsed.</summary>
        public int SkippedRows { get; private set; }

        /// <summary>One human-readable reason per skipped row, in input order.</summary>
        public List<string> Reasons { get; } = new List<string>();

        /// <summary>Fatal problem with the whole file (unreadable, malformed). Null when the file parsed.</summary>
        public string FileError { get; set; }

        public void Skip(string reason)
        {
            SkippedRows++;
            if (reason != null) Reasons.Add(reason);
        }
    }
}
