using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json;
using SectionBoxManager.Models;

namespace SectionBoxManager.Services
{
    /// <summary>
    /// Extra ACC-side context a manifest needs that the Revit-side preset can't
    /// know on its own. Collected from the user at export time.
    /// </summary>
    public class ManifestExportContext
    {
        /// <summary>ACC project GUID (as returned by APS Data Management). Required by the schema.</summary>
        public string AccProjectId { get; set; }

        /// <summary>Human-readable project name shown in ACC Datum. Defaults to the preset name.</summary>
        public string ProjectName { get; set; }

        /// <summary>APS Model Derivative URN for the federated model. Optional; drives clash enrichment in ACC Datum.</summary>
        public string ModelUrn { get; set; }

        /// <summary>Human-readable coordinate-system label.</summary>
        public string CoordinateSystem { get; set; } = "Internal (Revit)";

        /// <summary>Revit release the model was authored in (informational).</summary>
        public string RevitModelVersion { get; set; }
    }

    /// <summary>
    /// Maps a Revit-side <see cref="ZonePreset"/> to the <c>zone-manifest.json</c>
    /// contract consumed by ACC Datum (and any other reader of the schema at
    /// <c>schemas/zone-manifest-schema.json</c>). This is the SBM half of the
    /// bridge: SBM writes the manifest, ACC Datum reads it. The only coupling
    /// between the two repos is this JSON shape.
    ///
    /// All coordinates are emitted in Revit internal units (feet), matching the
    /// schema. Property + enum names are snake_case to match ACC Datum's
    /// <c>JsonStringEnumConverter(SnakeCaseLower)</c> deserializer.
    /// </summary>
    public static class ManifestExporter
    {
        /// <summary>Schema version this exporter targets (semantic version).</summary>
        public const string SchemaVersion = "1.1.0";

        /// <summary>Canonical location of the contract schema (emitted as $schema).</summary>
        public const string SchemaUrl =
            "https://github.com/NJHunter-BIMS/ACCDatum/blob/main/schemas/zone-manifest-schema.json";

        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Include,
        };

        // -----------------------------------------------------------------
        // Build
        // -----------------------------------------------------------------

        /// <summary>
        /// Build the manifest DTO graph from a preset plus the ACC-side context.
        /// Pure computation — no Revit document mutation, no I/O.
        /// </summary>
        public static ZoneManifestDto Build(ZonePreset preset, ManifestExportContext ctx, string publishedBy)
        {
            if (preset == null) throw new ArgumentNullException(nameof(preset));
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));

            string nowIso = Iso(DateTime.UtcNow);

            var zones = new List<ZoneDto>(preset.Zones?.Count ?? 0);
            foreach (var z in preset.Zones ?? Enumerable.Empty<Zone>())
                zones.Add(MapZone(z));

            return new ZoneManifestDto
            {
                Schema      = SchemaUrl,
                Version     = SchemaVersion,
                ManifestId  = preset.PresetId.ToString(),
                PublishedAt = nowIso,
                PublishedBy = string.IsNullOrWhiteSpace(publishedBy) ? "unknown" : publishedBy,
                Project = new ProjectDto
                {
                    AccProjectId     = ctx.AccProjectId ?? string.Empty,
                    Name             = string.IsNullOrWhiteSpace(ctx.ProjectName) ? preset.Name : ctx.ProjectName,
                    ModelUrn         = string.IsNullOrWhiteSpace(ctx.ModelUrn) ? null : ctx.ModelUrn,
                    CoordinateSystem = string.IsNullOrWhiteSpace(ctx.CoordinateSystem) ? null : ctx.CoordinateSystem,
                },
                SpatialGrid = MapGrid(preset),
                Zones       = zones,
                Team        = MapTeam(preset),
                Sync = new SyncStateDto
                {
                    LastRevitSync    = nowIso,
                    LastAccClashSync = nowIso,
                    RevitModelVersion = string.IsNullOrWhiteSpace(ctx.RevitModelVersion) ? null : ctx.RevitModelVersion,
                },
                // v1.1.0: record any coordinate transform applied before export.
                // No transform is recorded on the preset today, so we emit the
                // explicit "none" form (schema-valid) rather than omitting it.
                // TODO: when a ZonePreset carries an applied shared-coordinate /
                // Align translation, surface it here instead of the default.
                CoordinateTransform = new CoordinateTransformDto
                {
                    Applied     = false,
                    Source      = "none",
                    Translation = null,
                    Description = null,
                },
            };
        }

        /// <summary>Serialize a manifest DTO to a pretty-printed JSON string.</summary>
        public static string ToJson(ZoneManifestDto manifest)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            return JsonConvert.SerializeObject(manifest, Settings);
        }

        /// <summary>Serialize a manifest DTO to a pretty-printed JSON file. Overwrites.</summary>
        public static void WriteToFile(ZoneManifestDto manifest, string path)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path required.", nameof(path));
            try
            {
                File.WriteAllText(path, ToJson(manifest));
                Log.Info($"ManifestExporter: wrote manifest '{manifest.ManifestId}' " +
                         $"({manifest.Zones?.Count ?? 0} zones) to '{path}'.");
            }
            catch (Exception ex)
            {
                Log.Error($"ManifestExporter: failed to write manifest to '{path}'.", ex);
                throw;
            }
        }

        // -----------------------------------------------------------------
        // Mapping helpers
        // -----------------------------------------------------------------

        private static SpatialGridDto MapGrid(ZonePreset preset)
        {
            var columns = ZipAxes(preset.ColumnNames, preset.ColumnPositions);
            var rows    = ZipAxes(preset.RowNames, preset.RowPositions);

            var levels = (preset.Levels ?? new List<LevelDefinition>())
                .Select(l => new LevelDatumDto { Name = l.Name ?? string.Empty, Elevation = l.Elevation })
                .ToList();

            // Prefer the stored master bounds; fall back to the AABB of all zones
            // so an older preset without them still yields a valid manifest.
            BoundingBoxDto bounds = (preset.MasterMin != null && preset.MasterMax != null)
                ? Box(preset.MasterMin, preset.MasterMax)
                : ComputeZoneAabb(preset);

            return new SpatialGridDto
            {
                Columns      = columns,
                Rows         = rows,
                Levels       = levels,
                MasterBounds = bounds,
                XyMargin     = preset.DefaultXYMargin,
                ZPadding     = preset.DefaultZPadding,
                Units        = "feet", // v1.1.0: Revit internal units are always feet
            };
        }

        private static ZoneDto MapZone(Zone z)
        {
            var disciplines = (z.DisciplineStatuses ?? new List<DisciplineStatus>())
                .Select(d => new DisciplineStatusDto
                {
                    Discipline      = d.Discipline ?? string.Empty,
                    Status          = MapStatus(d.Status),
                    PercentComplete = PercentForStatus(d.Status),
                })
                .ToList();

            var clashSummary = MapClashSummary(z.Clashes);
            int avgPct = disciplines.Count > 0
                ? (int)Math.Round(disciplines.Average(d => d.PercentComplete))
                : PercentForStatus(z.Status);

            return new ZoneDto
            {
                ZoneId     = z.ZoneId.ToString(),
                Name       = z.Name ?? string.Empty,
                GridColumn = z.GridColumn ?? string.Empty,
                GridRow    = z.GridRow ?? string.Empty,
                Bounds     = Box(z.Min, z.Max),
                LevelBinding = new ZoneLevelBindingDto
                {
                    Bottom = new LevelDatumDto { Name = z.BottomLevelName ?? string.Empty, Elevation = z.BottomElevation },
                    Top    = new LevelDatumDto { Name = z.TopLevelName    ?? string.Empty, Elevation = z.TopElevation },
                },
                Status          = MapStatus(z.Status),
                AssignedTo      = string.IsNullOrWhiteSpace(z.AssignedTo) ? null : z.AssignedTo,
                DisciplineStatus = disciplines,
                ClashSummary    = clashSummary,
                LinkedIssues    = new List<ZoneLinkedIssueDto>(), // ACC-side; populated by ACC Datum
                LinkedRfis      = new List<ZoneLinkedRfiDto>(),   // ACC-side; populated by ACC Datum
                Metrics = new ZoneMetricsDto
                {
                    // v1.1.0: null (not 0) means "not computed" — SBM does not
                    // count elements or track hours, so these are genuinely
                    // unknown and must not read as a real zero downstream.
                    ElementCount = null,
                    RiskScore    = RiskScore(clashSummary.Critical, 0, 0, avgPct),
                    HoursWorked  = null,
                },
                Tags = new List<string>(),
            };
        }

        private static ZoneClashSummaryDto MapClashSummary(List<ClashRecord> clashes)
        {
            var summary = new ZoneClashSummaryDto { ClashIds = new List<string>() };
            if (clashes == null) return summary;

            int i = 0;
            foreach (var c in clashes)
            {
                summary.Total++;
                summary.ClashIds.Add(c.Id ?? c.NavisGuid ?? ("clash-" + i));
                i++;

                bool resolved = c.UserResolved || c.IsResolved;
                if (resolved) { summary.Resolved++; continue; }

                // SBM severity is a coarse string bucket; map to the schema's
                // critical / warning buckets (severity thresholds on the ACC side).
                if (string.Equals(c.Severity, "Critical", StringComparison.OrdinalIgnoreCase))
                    summary.Critical++;
                else if (string.Equals(c.Severity, "Warning", StringComparison.OrdinalIgnoreCase))
                    summary.Warning++;
            }
            return summary;
        }

        private static List<TeamMemberDto> MapTeam(ZonePreset preset)
        {
            // SBM has no team roster; derive one from the distinct assignees on
            // the zones so ACC Datum shows who's working the model.
            var names = (preset.Zones ?? new List<Zone>())
                .Select(z => z.AssignedTo)
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return names
                .Select(n => new TeamMemberDto
                {
                    UserId      = Slug(n),
                    Name        = n,
                    Role        = "Detailer",
                    Disciplines = new List<string>(),
                })
                .ToList();
        }

        // -----------------------------------------------------------------
        // Small helpers
        // -----------------------------------------------------------------

        /// <summary>
        /// Risk score, mirroring ACC Datum's formula so the manifest carries a
        /// sensible value even before ACC Datum re-enriches from live clashes:
        /// (critical*15) + (openIssues*10) + (pendingRfis*8) + (100-percent)*0.3.
        /// </summary>
        private static int RiskScore(int critical, int openIssues, int pendingRfis, int percentComplete)
        {
            double score = (critical * 15) + (openIssues * 10) + (pendingRfis * 8) + ((100 - percentComplete) * 0.3);
            return score < 0 ? 0 : (int)Math.Round(score);
        }

        private static string MapStatus(ZoneStatus status)
        {
            switch (status)
            {
                case ZoneStatus.NotStarted: return "not_started";
                case ZoneStatus.InProgress: return "in_progress";
                case ZoneStatus.Complete:   return "complete";
                case ZoneStatus.Approved:   return "complete"; // ACC Datum has no "approved"; sign-off maps to complete
                default:                    return "not_started";
            }
        }

        private static int PercentForStatus(ZoneStatus status)
        {
            switch (status)
            {
                case ZoneStatus.NotStarted: return 0;
                case ZoneStatus.InProgress: return 50;
                case ZoneStatus.Complete:   return 100;
                case ZoneStatus.Approved:   return 100;
                default:                    return 0;
            }
        }

        private static List<GridAxisDto> ZipAxes(List<string> names, List<double> positions)
        {
            var result = new List<GridAxisDto>();
            if (names == null || positions == null) return result;
            int n = Math.Min(names.Count, positions.Count);
            for (int i = 0; i < n; i++)
                result.Add(new GridAxisDto { Name = names[i] ?? string.Empty, Position = positions[i] });
            return result;
        }

        private static BoundingBoxDto Box(XYZ min, XYZ max) => new BoundingBoxDto
        {
            Min = Point(min),
            Max = Point(max),
        };

        private static Point3dDto Point(XYZ p) => p == null
            ? new Point3dDto { X = 0, Y = 0, Z = 0 }
            : new Point3dDto { X = p.X, Y = p.Y, Z = p.Z };

        private static BoundingBoxDto ComputeZoneAabb(ZonePreset preset)
        {
            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
            bool any = false;

            foreach (var z in preset.Zones ?? Enumerable.Empty<Zone>())
            {
                if (z.Min == null || z.Max == null) continue;
                any = true;
                minX = Math.Min(minX, z.Min.X); minY = Math.Min(minY, z.Min.Y); minZ = Math.Min(minZ, z.Min.Z);
                maxX = Math.Max(maxX, z.Max.X); maxY = Math.Max(maxY, z.Max.Y); maxZ = Math.Max(maxZ, z.Max.Z);
            }

            if (!any)
                return new BoundingBoxDto { Min = new Point3dDto(), Max = new Point3dDto() };

            return new BoundingBoxDto
            {
                Min = new Point3dDto { X = minX, Y = minY, Z = minZ },
                Max = new Point3dDto { X = maxX, Y = maxY, Z = maxZ },
            };
        }

        private static string Slug(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "user";
            var chars = s.Trim().ToLowerInvariant()
                .Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')
                .ToArray();
            return new string(chars);
        }

        private static string Iso(DateTime utc) => utc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ");
    }

    // =====================================================================
    // DTOs — serialised with snake_case names to match the schema exactly.
    // Property/enum names must match schemas/zone-manifest-schema.json.
    // =====================================================================

    public class ZoneManifestDto
    {
        // $schema is emitted first as a pointer to the contract definition.
        [JsonProperty("$schema", Order = -2)] public string Schema { get; set; }
        [JsonProperty("version")]      public string Version { get; set; }
        [JsonProperty("manifest_id")]  public string ManifestId { get; set; }
        [JsonProperty("published_at")] public string PublishedAt { get; set; }
        [JsonProperty("published_by")] public string PublishedBy { get; set; }
        [JsonProperty("project")]      public ProjectDto Project { get; set; }
        [JsonProperty("spatial_grid")] public SpatialGridDto SpatialGrid { get; set; }
        [JsonProperty("zones")]        public List<ZoneDto> Zones { get; set; }
        [JsonProperty("team")]         public List<TeamMemberDto> Team { get; set; }
        [JsonProperty("sync")]         public SyncStateDto Sync { get; set; }
        // v1.1.0: optional record of a transform applied before export.
        [JsonProperty("coordinate_transform")] public CoordinateTransformDto CoordinateTransform { get; set; }
    }

    public class CoordinateTransformDto
    {
        [JsonProperty("applied")]     public bool Applied { get; set; }
        [JsonProperty("source")]      public string Source { get; set; } // none | project_location | manual
        [JsonProperty("translation")] public Point3dDto Translation { get; set; }
        [JsonProperty("description")] public string Description { get; set; }
    }

    public class ProjectDto
    {
        [JsonProperty("acc_project_id")]    public string AccProjectId { get; set; }
        [JsonProperty("name")]              public string Name { get; set; }
        [JsonProperty("model_urn")]         public string ModelUrn { get; set; }
        [JsonProperty("coordinate_system")] public string CoordinateSystem { get; set; }
    }

    public class Point3dDto
    {
        [JsonProperty("x")] public double X { get; set; }
        [JsonProperty("y")] public double Y { get; set; }
        [JsonProperty("z")] public double Z { get; set; }
    }

    public class BoundingBoxDto
    {
        [JsonProperty("min")] public Point3dDto Min { get; set; }
        [JsonProperty("max")] public Point3dDto Max { get; set; }
    }

    public class GridAxisDto
    {
        [JsonProperty("name")]     public string Name { get; set; }
        [JsonProperty("position")] public double Position { get; set; }
    }

    public class LevelDatumDto
    {
        [JsonProperty("name")]      public string Name { get; set; }
        [JsonProperty("elevation")] public double Elevation { get; set; }
    }

    public class SpatialGridDto
    {
        [JsonProperty("columns")]       public List<GridAxisDto> Columns { get; set; }
        [JsonProperty("rows")]          public List<GridAxisDto> Rows { get; set; }
        [JsonProperty("levels")]        public List<LevelDatumDto> Levels { get; set; }
        [JsonProperty("master_bounds")] public BoundingBoxDto MasterBounds { get; set; }
        [JsonProperty("xy_margin")]     public double XyMargin { get; set; }
        [JsonProperty("z_padding")]     public double ZPadding { get; set; }
        [JsonProperty("units")]         public string Units { get; set; } // v1.1.0: "feet"
    }

    public class DisciplineStatusDto
    {
        [JsonProperty("discipline")]       public string Discipline { get; set; }
        [JsonProperty("status")]           public string Status { get; set; }
        [JsonProperty("percent_complete")] public int PercentComplete { get; set; }
    }

    public class ZoneClashSummaryDto
    {
        [JsonProperty("total")]     public int Total { get; set; }
        [JsonProperty("critical")]  public int Critical { get; set; }
        [JsonProperty("warning")]   public int Warning { get; set; }
        [JsonProperty("resolved")]  public int Resolved { get; set; }
        [JsonProperty("clash_ids")] public List<string> ClashIds { get; set; }
    }

    public class ZoneLinkedIssueDto
    {
        [JsonProperty("issue_id")] public string IssueId { get; set; }
        [JsonProperty("summary")]  public string Summary { get; set; }
    }

    public class ZoneLinkedRfiDto
    {
        [JsonProperty("rfi_id")]  public string RfiId { get; set; }
        [JsonProperty("summary")] public string Summary { get; set; }
    }

    public class ZoneLevelBindingDto
    {
        [JsonProperty("bottom")] public LevelDatumDto Bottom { get; set; }
        [JsonProperty("top")]    public LevelDatumDto Top { get; set; }
    }

    public class ZoneMetricsDto
    {
        // v1.1.0: element_count and hours_worked are nullable — null means
        // "not computed" and must never be read as a real 0 downstream.
        [JsonProperty("element_count")] public int? ElementCount { get; set; }
        [JsonProperty("risk_score")]    public int RiskScore { get; set; }
        [JsonProperty("hours_worked")]  public double? HoursWorked { get; set; }
    }

    public class ZoneDto
    {
        [JsonProperty("zone_id")]          public string ZoneId { get; set; }
        [JsonProperty("name")]             public string Name { get; set; }
        [JsonProperty("grid_column")]      public string GridColumn { get; set; }
        [JsonProperty("grid_row")]         public string GridRow { get; set; }
        [JsonProperty("bounds")]           public BoundingBoxDto Bounds { get; set; }
        [JsonProperty("level_binding")]    public ZoneLevelBindingDto LevelBinding { get; set; }
        [JsonProperty("status")]           public string Status { get; set; }
        [JsonProperty("assigned_to")]      public string AssignedTo { get; set; }
        [JsonProperty("discipline_status")] public List<DisciplineStatusDto> DisciplineStatus { get; set; }
        [JsonProperty("clash_summary")]    public ZoneClashSummaryDto ClashSummary { get; set; }
        [JsonProperty("linked_issues")]    public List<ZoneLinkedIssueDto> LinkedIssues { get; set; }
        [JsonProperty("linked_rfis")]      public List<ZoneLinkedRfiDto> LinkedRfis { get; set; }
        [JsonProperty("metrics")]          public ZoneMetricsDto Metrics { get; set; }
        [JsonProperty("tags")]             public List<string> Tags { get; set; }
    }

    public class TeamMemberDto
    {
        [JsonProperty("user_id")]     public string UserId { get; set; }
        [JsonProperty("name")]        public string Name { get; set; }
        [JsonProperty("role")]        public string Role { get; set; }
        [JsonProperty("disciplines")] public List<string> Disciplines { get; set; }
    }

    public class SyncStateDto
    {
        [JsonProperty("last_revit_sync")]     public string LastRevitSync { get; set; }
        [JsonProperty("last_acc_clash_sync")] public string LastAccClashSync { get; set; }
        [JsonProperty("revit_model_version")] public string RevitModelVersion { get; set; }
    }
}
