using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using SectionBoxManager.Models;
using Newtonsoft.Json;

namespace SectionBoxManager.Services
{
    /// <summary>
    /// Persists zone presets in the Revit document using Extensible Storage.
    /// Data survives save/close/reopen cycles and is embedded in the .rvt file.
    /// 
    /// Storage strategy:
    ///   - One DataStorage element per preset
    ///   - Schema stores the serialized preset JSON
    ///   - Zone list is serialized as a single JSON blob (simpler than per-zone entities)
    /// </summary>
    public static class ZoneRegistry
    {
        private static readonly Guid SchemaGuid =
            new Guid("F7A1B2C3-D4E5-6789-ABCD-EF0123456789");

        private const string SCHEMA_NAME = "SBM_ZonePreset";
        private const string FIELD_PRESET_JSON = "PresetJson";
        private const string FIELD_PRESET_ID = "PresetId";
        private const string STORAGE_PREFIX = "SBM_Preset_";

        // =====================================================================
        // SAVE / LOAD
        // =====================================================================

        /// <summary>
        /// Save a preset to the document. Must be called inside a Transaction.
        /// Creates or updates the DataStorage element.
        /// </summary>
        public static void SavePreset(Document doc, ZonePreset preset)
        {
            preset.ModifiedAt = DateTime.UtcNow;

            Schema schema = GetOrCreateSchema();
            DataStorage storage = FindStorage(doc, preset.PresetId) ?? CreateStorage(doc);

            storage.Name = STORAGE_PREFIX + preset.PresetId.ToString("N").Substring(0, 8);

            Entity entity = new Entity(schema);
            entity.Set(FIELD_PRESET_ID, preset.PresetId.ToString());
            entity.Set(FIELD_PRESET_JSON, SerializePreset(preset));
            storage.SetEntity(entity);
        }

        /// <summary>
        /// Load a specific preset by ID.
        /// </summary>
        public static ZonePreset LoadPreset(Document doc, Guid presetId)
        {
            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema == null) return null;

            DataStorage storage = FindStorage(doc, presetId);
            if (storage == null) return null;

            Entity entity = storage.GetEntity(schema);
            if (!entity.IsValid()) return null;

            string json = entity.Get<string>(FIELD_PRESET_JSON);
            return DeserializePreset(json);
        }

        /// <summary>
        /// Load all presets in the document.
        /// </summary>
        public static List<ZonePreset> LoadAllPresets(Document doc)
        {
            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema == null) return new List<ZonePreset>();

            return new FilteredElementCollector(doc)
                .OfClass(typeof(DataStorage))
                .Cast<DataStorage>()
                .Where(ds => ds.Name?.StartsWith(STORAGE_PREFIX) == true)
                .Select(ds =>
                {
                    Entity entity = ds.GetEntity(schema);
                    if (!entity.IsValid()) return null;
                    string json = entity.Get<string>(FIELD_PRESET_JSON);
                    return DeserializePreset(json);
                })
                .Where(p => p != null)
                .ToList();
        }

        /// <summary>
        /// Delete a preset from the document. Must be inside a Transaction.
        /// </summary>
        public static bool DeletePreset(Document doc, Guid presetId)
        {
            DataStorage storage = FindStorage(doc, presetId);
            if (storage == null) return false;

            doc.Delete(storage.Id);
            return true;
        }

        // =====================================================================
        // ZONE QUERIES
        // =====================================================================

        /// <summary>
        /// Find all zones that contain a given point (e.g., for clash assignment).
        /// </summary>
        public static List<Zone> FindZonesAtPoint(ZonePreset preset, XYZ point)
        {
            return preset.Zones.Where(z => z.ContainsPoint(point)).ToList();
        }

        /// <summary>
        /// Find zones on a specific level.
        /// </summary>
        public static List<Zone> GetZonesForLevel(ZonePreset preset, ElementId levelId)
        {
            return preset.Zones
                .Where(z => z.BottomLevelId == levelId)
                .ToList();
        }

        /// <summary>
        /// Get zones assigned to a specific person.
        /// </summary>
        public static List<Zone> GetZonesForOwner(ZonePreset preset, string owner)
        {
            return preset.Zones
                .Where(z => string.Equals(z.AssignedTo, owner, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        /// <summary>
        /// Get zones with unresolved clashes, sorted by clash count descending.
        /// </summary>
        public static List<Zone> GetZonesWithClashes(ZonePreset preset)
        {
            return preset.Zones
                .Where(z => z.Clashes.Any(c => !c.IsResolved))
                .OrderByDescending(z => z.Clashes.Count(c => !c.IsResolved))
                .ToList();
        }

        /// <summary>
        /// Compute coverage statistics for a preset.
        /// </summary>
        public static PresetCoverage GetCoverage(ZonePreset preset)
        {
            int total = preset.Zones.Count;
            int done = preset.Zones.Count(z => z.Status == ZoneStatus.Complete || z.Status == ZoneStatus.Approved);
            int wip = preset.Zones.Count(z => z.Status == ZoneStatus.InProgress);
            int todo = preset.Zones.Count(z => z.Status == ZoneStatus.NotStarted);
            int withClashes = preset.Zones.Count(z => z.Clashes.Any(c => !c.IsResolved));
            int totalClashes = preset.Zones.Sum(z => z.Clashes.Count(c => !c.IsResolved));
            var owners = preset.Zones.Where(z => !string.IsNullOrEmpty(z.AssignedTo))
                .Select(z => z.AssignedTo).Distinct().ToList();

            return new PresetCoverage
            {
                TotalZones = total,
                Complete = done,
                InProgress = wip,
                NotStarted = todo,
                ZonesWithClashes = withClashes,
                TotalOpenClashes = totalClashes,
                ActiveDetailers = owners,
                CoveragePercent = total > 0 ? (double)done / total * 100 : 0
            };
        }

        // =====================================================================
        // INTERNAL HELPERS
        // =====================================================================

        private static Schema GetOrCreateSchema()
        {
            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema != null) return schema;

            SchemaBuilder sb = new SchemaBuilder(SchemaGuid);
            sb.SetSchemaName(SCHEMA_NAME);
            sb.SetDocumentation("Section Box Manager zone preset storage");
            sb.SetReadAccessLevel(AccessLevel.Public);
            sb.SetWriteAccessLevel(AccessLevel.Public);

            sb.AddSimpleField(FIELD_PRESET_ID, typeof(string));
            sb.AddSimpleField(FIELD_PRESET_JSON, typeof(string));

            return sb.Finish();
        }

        private static DataStorage FindStorage(Document doc, Guid presetId)
        {
            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema == null) return null;

            return new FilteredElementCollector(doc)
                .OfClass(typeof(DataStorage))
                .Cast<DataStorage>()
                .FirstOrDefault(ds =>
                {
                    Entity entity = ds.GetEntity(schema);
                    if (!entity.IsValid()) return false;
                    string id = entity.Get<string>(FIELD_PRESET_ID);
                    return id == presetId.ToString();
                });
        }

        private static DataStorage CreateStorage(Document doc)
        {
            return DataStorage.Create(doc);
        }

        /// <summary>
        /// Serialize preset to JSON. XYZ and ElementId need custom handling
        /// since they're not directly serializable.
        /// </summary>
        private static string SerializePreset(ZonePreset preset)
        {
            // Convert to a serializable DTO
            // TODO: Implement proper DTO mapping for XYZ → {X,Y,Z} and ElementId → long
            return JsonConvert.SerializeObject(preset, new JsonSerializerSettings
            {
                Formatting = Formatting.None, // compact for storage
                NullValueHandling = NullValueHandling.Ignore
            });
        }

        private static ZonePreset DeserializePreset(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;

            return JsonConvert.DeserializeObject<ZonePreset>(json, new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore
            });
        }
    }

    public class PresetCoverage
    {
        public int TotalZones { get; set; }
        public int Complete { get; set; }
        public int InProgress { get; set; }
        public int NotStarted { get; set; }
        public int ZonesWithClashes { get; set; }
        public int TotalOpenClashes { get; set; }
        public List<string> ActiveDetailers { get; set; } = new();
        public double CoveragePercent { get; set; }
    }
}
