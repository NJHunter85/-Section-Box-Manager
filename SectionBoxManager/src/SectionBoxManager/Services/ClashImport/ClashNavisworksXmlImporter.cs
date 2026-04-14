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
    /// find inside each one.
    ///
    /// If the root element has a <c>units=</c> attribute, that overrides
    /// the <see cref="ImportOptions.SourceUnit"/> for this import run.
    /// </summary>
    public class ClashNavisworksXmlImporter : IClashImporter
    {
        public List<ClashRecord> Import(string path, ImportOptions options)
        {
            var results = new List<ClashRecord>();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return results;

            XDocument doc;
            try { doc = XDocument.Load(path); }
            catch { return results; }
            if (doc.Root == null) return results;

            // Detect units from the document if the author emitted them.
            var unitsAttr = doc.Descendants()
                               .Attributes("units")
                               .FirstOrDefault()?.Value;
            if (!string.IsNullOrEmpty(unitsAttr))
            {
                var detected = DetectUnit(unitsAttr);
                if (detected.HasValue) options.SourceUnit = detected.Value;
            }

            int autoId = 1;
            foreach (var cr in doc.Descendants("clashresult"))
            {
                string name = cr.Attribute("name")?.Value ?? $"Clash{autoId}";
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
                double x = 0, y = 0, z = 0;
                if (pos != null)
                {
                    x = ParseDouble(pos.Attribute("x")?.Value);
                    y = ParseDouble(pos.Attribute("y")?.Value);
                    z = ParseDouble(pos.Attribute("z")?.Value);
                }

                // Source / target: first two <clashobject> descendants.
                var objects = cr.Descendants("clashobject").ToList();
                string source = objects.Count > 0 ? ExtractObjectName(objects[0]) : null;
                string target = objects.Count > 1 ? ExtractObjectName(objects[1]) : null;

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
        /// Prefers the "Item Name" / "Name" objectattribute pair, falls
        /// back to the last segment of the &lt;pathlink&gt;.
        /// </summary>
        private static string ExtractObjectName(XElement obj)
        {
            foreach (var a in obj.Descendants("objectattribute"))
            {
                var attrName = a.Element("name")?.Value;
                if (string.Equals(attrName, "Item Name", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(attrName, "Name", StringComparison.OrdinalIgnoreCase))
                {
                    var val = a.Element("value")?.Value;
                    if (!string.IsNullOrEmpty(val)) return val;
                }
            }

            var pathlink = obj.Element("pathlink");
            if (pathlink != null)
            {
                var last = pathlink.Descendants().LastOrDefault()?.Value;
                if (!string.IsNullOrEmpty(last)) return last;
            }

            return null;
        }

        private static double ParseDouble(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return 0.0;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                ? v : 0.0;
        }
    }
}
