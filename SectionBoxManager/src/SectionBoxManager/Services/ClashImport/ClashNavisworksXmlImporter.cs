using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using SectionBoxManager.Models;

namespace SectionBoxManager.Services.ClashImport
{
    /// <summary>
    /// Parses clash reports produced by Navisworks Clash Detective's
    /// "XML" / "XML 2" export. The format varies across Navisworks versions
    /// so this importer is deliberately forgiving — it walks the document
    /// looking for &lt;clashresult&gt; nodes and pulls whatever it can
    /// find inside each one. Nodes without a usable &lt;pos3f&gt; position
    /// are skipped and counted in <see cref="Diagnostics"/> (a clash with
    /// no location can never be assigned to a zone).
    ///
    /// If the root element has a <c>units=</c> attribute, that overrides
    /// the <see cref="ImportOptions.SourceUnit"/> for this import run.
    /// </summary>
    public class ClashNavisworksXmlImporter : IClashImporter
    {
        public ImportDiagnostics Diagnostics { get; private set; } = new ImportDiagnostics();

        public List<ClashRecord> Import(string path, ImportOptions options)
        {
            Diagnostics = new ImportDiagnostics();

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                Diagnostics.FileError = $"File not found: {path}";
                Log.Error("Navisworks XML clash import: " + Diagnostics.FileError);
                return new List<ClashRecord>();
            }

            string content;
            try { content = File.ReadAllText(path); }
            catch (Exception ex)
            {
                Diagnostics.FileError = $"Could not read file: {ex.Message}";
                Log.Error($"Navisworks XML clash import: failed to read '{path}'", ex);
                return new List<ClashRecord>();
            }

            var results = ParseContent(content, options);
            Log.Info($"Navisworks XML clash import: '{path}' -> {results.Count} clashes, " +
                     $"{Diagnostics.SkippedRows} clash nodes skipped.");
            return results;
        }

        /// <summary>
        /// Parse XML content directly (no file I/O). Used by <see cref="Import"/>
        /// and directly testable against fixture strings. Resets and fills
        /// <see cref="Diagnostics"/>.
        /// </summary>
        public List<ClashRecord> ParseContent(string content, ImportOptions options)
        {
            Diagnostics = new ImportDiagnostics();
            var results = new List<ClashRecord>();

            XDocument doc;
            try { doc = XDocument.Parse(content); }
            catch (Exception ex)
            {
                Diagnostics.FileError = $"Not valid XML: {ex.Message}";
                Log.Error("Navisworks XML clash import: " + Diagnostics.FileError, ex);
                return results;
            }
            if (doc.Root == null)
            {
                Diagnostics.FileError = "XML document has no root element.";
                Log.Error("Navisworks XML clash import: " + Diagnostics.FileError);
                return results;
            }

            // Detect units from the document if the author emitted them.
            var unitsAttr = doc.Descendants()
                               .Attributes("units")
                               .FirstOrDefault()?.Value;
            if (!string.IsNullOrEmpty(unitsAttr))
            {
                var detected = DetectUnit(unitsAttr);
                if (detected.HasValue)
                {
                    options.SourceUnit = detected.Value;
                }
                else
                {
                    Log.Warn($"Navisworks XML clash import: unrecognised units attribute " +
                             $"'{unitsAttr}' — keeping user-selected {options.SourceUnit}.");
                }
            }

            int autoId = 1;
            foreach (var cr in doc.Descendants("clashresult"))
            {
                string name = cr.Attribute("name")?.Value ?? $"Clash{autoId}";
                string guid = cr.Attribute("guid")?.Value;
                string description =
                    cr.Element("description")?.Value
                    ?? cr.Attribute("description")?.Value
                    ?? name;
                string status =
                    cr.Element("resultstatus")?.Value
                    ?? cr.Attribute("status")?.Value
                    ?? string.Empty;

                // Position: first <pos3f> anywhere inside this clashresult.
                var pos = cr.Descendants("pos3f").FirstOrDefault();
                if (pos == null)
                {
                    string reason = $"Clash '{name}': no <pos3f> position node.";
                    Diagnostics.Skip(reason);
                    Log.Warn("Navisworks XML clash import: skipped node. " + reason);
                    autoId++;
                    continue;
                }

                if (!TryParseDouble(pos.Attribute("x")?.Value, out double x)
                    || !TryParseDouble(pos.Attribute("y")?.Value, out double y)
                    || !TryParseDouble(pos.Attribute("z")?.Value, out double z))
                {
                    string reason = $"Clash '{name}': unparseable <pos3f> coordinates " +
                        $"('{pos.Attribute("x")?.Value}', '{pos.Attribute("y")?.Value}', '{pos.Attribute("z")?.Value}').";
                    Diagnostics.Skip(reason);
                    Log.Warn("Navisworks XML clash import: skipped node. " + reason);
                    autoId++;
                    continue;
                }

                // Source / target: first two <clashobject> descendants.
                var objects = cr.Descendants("clashobject").ToList();
                string source = objects.Count > 0 ? ExtractObjectName(objects[0]) : null;
                string target = objects.Count > 1 ? ExtractObjectName(objects[1]) : null;

                // Enclosing <clashtest name="..."> gives the best
                // discipline signal when source/target names only
                // carry material strings (common in Navisworks reports
                // exported with smarttags-only element details).
                string testName = cr.Ancestors("clashtest")
                                    .Select(a => a.Attribute("name")?.Value)
                                    .FirstOrDefault(v => !string.IsNullOrEmpty(v));

                // Grid location like "A-02 : L16" - surfaced as a row
                // tooltip in the Navigator when present.
                string gridLocation = cr.Element("gridlocation")?.Value;

                results.Add(new ClashRecord
                {
                    Id            = name,
                    Description   = description,
                    Severity      = MapSeverity(status),
                    Location      = options.ConvertPoint(x, y, z),
                    SourceElement = source,
                    TargetElement = target,
                    DetectedAt    = DateTime.UtcNow,
                    IsResolved    = IsResolvedStatus(status),
                    TestName      = testName,
                    GridLocation  = gridLocation,
                    NavisGuid     = guid,
                });
                autoId++;
            }

            return results;
        }

        // -----------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------

        private static ClashSourceUnit? DetectUnit(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            var s = raw.Trim().ToLowerInvariant();
            if (s.Contains("mm") || s == "millimeters" || s == "millimeter") return ClashSourceUnit.Millimeters;
            if (s.Contains("meter") || s == "m")                             return ClashSourceUnit.Meters;
            if (s.Contains("foot") || s.Contains("feet") || s == "ft")       return ClashSourceUnit.Feet;
            if (s.Contains("inch") || s == "in")                             return ClashSourceUnit.Inches;
            return null;
        }

        /// <summary>
        /// Maps Navisworks status strings ("new", "active", "reviewed", "approved",
        /// "resolved") to our three-level severity bucket.
        /// </summary>
        private static string MapSeverity(string status)
        {
            if (string.IsNullOrEmpty(status)) return "Info";
            var s = status.ToLowerInvariant();
            if (s.Contains("new") || s.Contains("active")) return "Critical";
            if (s.Contains("review"))                       return "Warning";
            if (s.Contains("approved") || s.Contains("resolved")) return "Info";
            return "Info";
        }

        private static bool IsResolvedStatus(string status)
        {
            if (string.IsNullOrEmpty(status)) return false;
            var s = status.ToLowerInvariant();
            return s.Contains("resolved") || s.Contains("approved");
        }

        /// <summary>
        /// Pulls a human-readable name from a &lt;clashobject&gt; element.
        /// Tries, in order:
        ///   1. <c>objectattribute</c> with name "Item Name" / "Name"
        ///      (classic report format - element category lands here)
        ///   2. <c>smarttags/smarttag</c> with name "Item Name"
        ///      (newer Navisworks exports put it here instead; the value
        ///      is often a material string, but it's better than null)
        ///   3. last segment of <c>pathlink</c> (fallback)
        /// Returns null if nothing usable is found.
        /// </summary>
        private static string ExtractObjectName(XElement obj)
        {
            // 1. Classic <objectattribute> path.
            foreach (var a in obj.Descendants("objectattribute"))
            {
                var attrName = a.Element("name")?.Value;
                if (IsItemNameKey(attrName))
                {
                    var val = a.Element("value")?.Value;
                    if (!string.IsNullOrEmpty(val)) return val;
                }
            }

            // 2. <smarttags>/<smarttag> path - Navisworks exports with
            // the "Item Name" checkbox but without deeper property
            // serialization land the name here.
            foreach (var st in obj.Descendants("smarttag"))
            {
                var tagName = st.Element("name")?.Value;
                if (IsItemNameKey(tagName))
                {
                    var val = st.Element("value")?.Value;
                    if (!string.IsNullOrEmpty(val)) return val;
                }
            }

            // 3. <pathlink> tail.
            var pathlink = obj.Element("pathlink");
            if (pathlink != null)
            {
                var last = pathlink.Descendants().LastOrDefault()?.Value;
                if (!string.IsNullOrEmpty(last)) return last;
            }

            return null;
        }

        private static bool IsItemNameKey(string key)
            => string.Equals(key, "Item Name", StringComparison.OrdinalIgnoreCase)
               || string.Equals(key, "Name",      StringComparison.OrdinalIgnoreCase);

        private static bool TryParseDouble(string s, out double value)
        {
            value = 0.0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }
}
