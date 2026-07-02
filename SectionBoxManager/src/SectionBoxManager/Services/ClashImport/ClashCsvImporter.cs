using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SectionBoxManager.Models;

namespace SectionBoxManager.Services.ClashImport
{
    /// <summary>
    /// Parses clash reports written as CSV. Expected header row (case-insensitive):
    ///   id, description, severity, x, y, z, source, target, detected, resolved
    /// All columns are optional except x, y, z (a clash with no parseable
    /// location is skipped and counted in <see cref="Diagnostics"/>).
    /// Numbers use invariant culture. Quoted fields with commas and escaped
    /// quotes ("") are supported; multi-line fields are not.
    /// </summary>
    public class ClashCsvImporter : IClashImporter
    {
        public ImportDiagnostics Diagnostics { get; private set; } = new ImportDiagnostics();

        public List<ClashRecord> Import(string path, ImportOptions options)
        {
            Diagnostics = new ImportDiagnostics();

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                Diagnostics.FileError = $"File not found: {path}";
                Log.Error("CSV clash import: " + Diagnostics.FileError);
                return new List<ClashRecord>();
            }

            string content;
            try { content = File.ReadAllText(path); }
            catch (Exception ex)
            {
                Diagnostics.FileError = $"Could not read file: {ex.Message}";
                Log.Error($"CSV clash import: failed to read '{path}'", ex);
                return new List<ClashRecord>();
            }

            var results = ParseContent(content, options);
            Log.Info($"CSV clash import: '{path}' -> {results.Count} clashes, " +
                     $"{Diagnostics.SkippedRows} rows skipped.");
            return results;
        }

        /// <summary>
        /// Parse CSV content directly (no file I/O). Used by <see cref="Import"/>
        /// and directly testable against fixture strings. Resets and fills
        /// <see cref="Diagnostics"/>.
        /// </summary>
        public List<ClashRecord> ParseContent(string content, ImportOptions options)
        {
            Diagnostics = new ImportDiagnostics();
            var results = new List<ClashRecord>();
            if (string.IsNullOrEmpty(content)) return results;

            string[] lines = content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            if (lines.Length < 1) return results;

            // Header mapping.
            var headers = ParseCsvLine(lines[0]);
            var idx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < headers.Count; i++)
                idx[headers[i].Trim()] = i;

            int Col(string name) => idx.TryGetValue(name, out var i) ? i : -1;
            int cId = Col("id");
            int cDesc = Col("description");
            int cSev = Col("severity");
            int cX = Col("x");
            int cY = Col("y");
            int cZ = Col("z");
            int cSrc = Col("source");
            int cTgt = Col("target");
            int cDet = Col("detected");
            int cRes = Col("resolved");

            if (cX < 0 || cY < 0 || cZ < 0)
            {
                Diagnostics.FileError =
                    "Header row is missing the required x, y, z columns. " +
                    $"Found columns: {string.Join(", ", headers)}";
                Log.Error("CSV clash import: " + Diagnostics.FileError);
                return results;
            }

            for (int li = 1; li < lines.Length; li++)
            {
                var line = lines[li];
                if (string.IsNullOrWhiteSpace(line)) continue;
                var fields = ParseCsvLine(line);

                // A clash without a parseable location can never be assigned
                // to a zone — skip it loudly instead of importing it at (0,0,0).
                if (!TryParseDouble(GetField(fields, cX), out double x)
                    || !TryParseDouble(GetField(fields, cY), out double y)
                    || !TryParseDouble(GetField(fields, cZ), out double z))
                {
                    string reason = $"Line {li + 1}: unparseable x/y/z " +
                        $"('{GetField(fields, cX)}', '{GetField(fields, cY)}', '{GetField(fields, cZ)}').";
                    Diagnostics.Skip(reason);
                    Log.Warn("CSV clash import: skipped row. " + reason);
                    continue;
                }

                results.Add(new ClashRecord
                {
                    Id            = GetField(fields, cId),
                    Description   = GetField(fields, cDesc),
                    Severity      = GetField(fields, cSev) ?? "Info",
                    Location      = options.ConvertPoint(x, y, z),
                    SourceElement = GetField(fields, cSrc),
                    TargetElement = GetField(fields, cTgt),
                    DetectedAt    = ParseDate(GetField(fields, cDet)),
                    IsResolved    = ParseBool(GetField(fields, cRes)),
                });
            }

            return results;
        }

        // -----------------------------------------------------------------
        // Parsing helpers
        // -----------------------------------------------------------------

        private static string GetField(List<string> fields, int index)
        {
            if (index < 0 || index >= fields.Count) return null;
            return fields[index]?.Trim();
        }

        private static bool TryParseDouble(string s, out double value)
        {
            value = 0.0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static DateTime ParseDate(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return DateTime.MinValue;
            return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var v)
                ? v : DateTime.MinValue;
        }

        private static bool ParseBool(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim().ToLowerInvariant();
            return s == "true" || s == "1" || s == "yes" || s == "y";
        }

        /// <summary>
        /// Minimal CSV line parser: supports double-quoted fields containing
        /// commas and escaped quotes (""). Does NOT handle multi-line fields.
        /// </summary>
        private static List<string> ParseCsvLine(string line)
        {
            var result = new List<string>();
            if (line == null) return result;

            var sb = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            sb.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
                else
                {
                    if (c == ',')
                    {
                        result.Add(sb.ToString());
                        sb.Clear();
                    }
                    else if (c == '"' && sb.Length == 0)
                    {
                        inQuotes = true;
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }
            }
            result.Add(sb.ToString());
            return result;
        }
    }
}
