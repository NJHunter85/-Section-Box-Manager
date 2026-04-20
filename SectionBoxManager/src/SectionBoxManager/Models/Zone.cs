using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace SectionBoxManager.Models
{
    /// <summary>
    /// Status of a zone's detailing progress.
    /// </summary>
    public enum ZoneStatus
    {
        NotStarted,
        InProgress,
        Complete,
        Approved
    }

    /// <summary>
    /// A single clash record associated with a zone.
    /// Populated from ACC/Navisworks clash reports.
    /// </summary>
    public class ClashRecord
    {
        public string Id { get; set; }
        public string Description { get; set; }
        public string Severity { get; set; } // "Critical", "Warning", "Info"
        public XYZ Location { get; set; }
        public string SourceElement { get; set; }
        public string TargetElement { get; set; }
        public DateTime DetectedAt { get; set; }

        /// <summary>
        /// Navisworks' own resolution status (e.g. "Approved" / "Resolved"
        /// in the exported report). Set by the importer; not mutated by
        /// the user. Use <see cref="UserResolved"/> for the user's own
        /// mark in this addin.
        /// </summary>
        public bool IsResolved { get; set; }

        /// <summary>
        /// Name of the enclosing Navisworks clash test, e.g.
        /// "B1 - DUCT v PIPE". Many Navisworks exports bury element
        /// type info in <c>smarttag</c> material names rather than
        /// element category, so the test name is often the most
        /// reliable discipline signal. Null when the source report
        /// doesn't carry a test grouping.
        /// </summary>
        public string TestName { get; set; }

        /// <summary>
        /// Navisworks-reported grid coordinate of the clash, e.g.
        /// "A-02 : L16". Optional - used for Navigator tooltips and
        /// surfaces the Navisworks grid-location string verbatim.
        /// </summary>
        public string GridLocation { get; set; }

        /// <summary>
        /// Stable identifier from the source report, used to preserve
        /// user-mutable state (<see cref="UserResolved"/>, etc.) across
        /// re-imports of the same clash report. For Navisworks XML this
        /// is the <c>&lt;clashresult guid="..."/&gt;</c> attribute, which
        /// remains stable across test re-runs unless the underlying
        /// geometry changes meaningfully. Null for sources that don't
        /// carry a stable ID (e.g. most CSV exports).
        /// </summary>
        public string NavisGuid { get; set; }

        /// <summary>
        /// User's own resolution mark on this clash. Distinct from
        /// <see cref="IsResolved"/>, which reflects Navisworks' status
        /// at the time of import. Counts toward clash-progress stats
        /// and is preserved across re-imports via <see cref="NavisGuid"/>.
        /// </summary>
        public bool UserResolved { get; set; }

        /// <summary>When <see cref="UserResolved"/> was last set to true.</summary>
        public DateTime? ResolvedAt { get; set; }

        /// <summary>
        /// Revit username (from <c>Application.Username</c>) who set
        /// <see cref="UserResolved"/>=true. Informational only.
        /// </summary>
        public string ResolvedBy { get; set; }

        /// <summary>
        /// Free-form user note. Editable from the clash detail grid in
        /// the Navigator. Preserved across re-imports via
        /// <see cref="NavisGuid"/>, same as the resolution mark.
        /// </summary>
        public string Notes { get; set; }
    }

    /// <summary>
    /// Per-discipline progress within a zone.
    /// </summary>
    public class DisciplineStatus
    {
        public string Discipline { get; set; } // "Mechanical", "Electrical", "Plumbing", "Fire Protection"
        public ZoneStatus Status { get; set; }
        public int ClashCount { get; set; }
    }

    /// <summary>
    /// Represents a single voxel zone — one cell in the spatial grid.
    /// This is the fundamental data unit of the entire system.
    /// </summary>
    public class Zone
    {
        // Identity
        public Guid ZoneId { get; set; } = Guid.NewGuid();
        public string Name { get; set; }         // e.g., "C2"
        public string GridColumn { get; set; }    // e.g., "C" (from Revit grid)
        public string GridRow { get; set; }       // e.g., "2" (from Revit grid)

        // Spatial bounds
        public XYZ Min { get; set; }
        public XYZ Max { get; set; }
        public double XYMargin { get; set; } = 2.0; // overlap margin in feet

        // Level binding
        public ElementId BottomLevelId { get; set; }
        public ElementId TopLevelId { get; set; }
        public string BottomLevelName { get; set; }
        public string TopLevelName { get; set; }
        public double BottomElevation { get; set; }
        public double TopElevation { get; set; }

        // View binding
        public ElementId ViewId { get; set; }     // The View3D element this zone controls
        public ElementId ViewTemplateId { get; set; }

        // Status tracking
        public ZoneStatus Status { get; set; } = ZoneStatus.NotStarted;
        public string AssignedTo { get; set; }
        public DateTime? LastModified { get; set; }
        public List<DisciplineStatus> DisciplineStatuses { get; set; } = new();
        public List<ClashRecord> Clashes { get; set; } = new();

        // Hierarchy (for split/merge tracking)
        public Guid? ParentZoneId { get; set; }
        public List<Guid> ChildZoneIds { get; set; } = new();

        /// <summary>
        /// Total width of the section box in X.
        /// </summary>
        public double Width => Max.X - Min.X;

        /// <summary>
        /// Total depth of the section box in Y.
        /// </summary>
        public double Depth => Max.Y - Min.Y;

        /// <summary>
        /// Total height of the section box in Z (floor-to-floor + padding).
        /// </summary>
        public double Height => Max.Z - Min.Z;

        /// <summary>
        /// Check if a point falls within this zone's bounding box.
        /// Used for clash-to-zone assignment.
        /// </summary>
        public bool ContainsPoint(XYZ point)
        {
            return point.X >= Min.X && point.X <= Max.X
                && point.Y >= Min.Y && point.Y <= Max.Y
                && point.Z >= Min.Z && point.Z <= Max.Z;
        }

        /// <summary>
        /// Check if this zone overlaps with another zone.
        /// </summary>
        public bool OverlapsWith(Zone other)
        {
            return Min.X < other.Max.X && Max.X > other.Min.X
                && Min.Y < other.Max.Y && Max.Y > other.Min.Y
                && Min.Z < other.Max.Z && Max.Z > other.Min.Z;
        }

        /// <summary>
        /// Create a BoundingBoxXYZ for Revit section box assignment.
        /// </summary>
        public BoundingBoxXYZ ToBoundingBox()
        {
            return new BoundingBoxXYZ
            {
                Min = Min,
                Max = Max,
                Enabled = true
            };
        }
    }

    /// <summary>
    /// The complete zone preset — defines how a building volume is partitioned.
    /// This is the "recipe" that can be saved, loaded, and re-applied.
    /// </summary>
    public class ZonePreset
    {
        public Guid PresetId { get; set; } = Guid.NewGuid();
        public string Name { get; set; }          // e.g., "Data Center - Civil Utilities"
        public string Description { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime ModifiedAt { get; set; } = DateTime.UtcNow;

        // The master bounding box encompassing all zones
        public XYZ MasterMin { get; set; }
        public XYZ MasterMax { get; set; }

        /// <summary>
        /// Axis-aligned bounding box of the model's native building
        /// geometry at the time this preset was generated. Captured
        /// once so the Zone Map can render it as a spatial-context
        /// backdrop (and so the generator can warn when zone extents
        /// don't overlap the actual model). Null on older presets
        /// that pre-date the outline feature.
        /// </summary>
        public XYZ ModelBoundsMin { get; set; }

        /// <summary>
        /// See <see cref="ModelBoundsMin"/>.
        /// </summary>
        public XYZ ModelBoundsMax { get; set; }

        // Grid definition (derived from Revit grids or user-defined)
        public List<string> ColumnNames { get; set; } = new();  // ["A","B","C","D","E"]
        public List<double> ColumnPositions { get; set; } = new(); // X coords of grid lines
        public List<string> RowNames { get; set; } = new();     // ["1","2","3","4"]
        public List<double> RowPositions { get; set; } = new();    // Y coords of grid lines

        // Level definition
        public List<LevelDefinition> Levels { get; set; } = new();

        // All zones in this preset
        public List<Zone> Zones { get; set; } = new();

        // Settings
        public double DefaultXYMargin { get; set; } = 2.0;
        public double DefaultZPadding { get; set; } = 1.0;
        public string NamingConvention { get; set; } = "{Column}{Row}"; // supports {Column}, {Row}, {Level}
    }

    /// <summary>
    /// A level in the preset's level stack.
    /// </summary>
    public class LevelDefinition
    {
        public ElementId LevelId { get; set; }
        public string Name { get; set; }
        public double Elevation { get; set; }
    }
}
