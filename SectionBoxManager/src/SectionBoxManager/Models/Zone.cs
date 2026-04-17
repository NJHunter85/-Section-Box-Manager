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
