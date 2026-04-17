using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using SectionBoxManager.Models;

namespace SectionBoxManager.Services
{
    /// <summary>
    /// Export and import a portable JSON snapshot of user-mutable
    /// progress data - zone status / ownership and per-clash resolution
    /// marks / notes - for a single preset.
    ///
    /// Primary purpose: belt-and-suspenders backup against Extensible
    /// Storage loss (accidental cleanup, rvt restore from an old
    /// backup, etc.). Secondary purpose: hand off progress to another
    /// workstation without worksharing.
    ///
    /// NOT a replacement for the ES round-trip; the .rvt remains the
    /// source of truth. A snapshot is a point-in-time dump.
    /// </summary>
    public static class ProgressSnapshotService
    {
        /// <summary>
        /// On-disk schema version. Bump when making a breaking change to
        /// the snapshot shape; importers should refuse unknown versions.
        /// </summary>
        public const int CurrentVersion = 1;

        // -----------------------------------------------------------------
        // Export
        // -----------------------------------------------------------------

        /// <summary>
        /// Build a snapshot from the supplied preset. Only zones with
        /// non-default state and clashes with a <c>NavisGuid</c> plus
        /// some user-mutable value are included - keeps the file
        /// focused on actual work rather than a dump of every row.
        /// </summary>
        public static ProgressSnapshot Build(ZonePreset preset, string exportedBy)
        {
            if (preset == null) throw new ArgumentNullException(nameof(preset));

            var snap = new ProgressSnapshot
            {
                Version      = CurrentVersion,
                PresetId     = preset.PresetId,
                PresetName   = preset.Name,
                ExportedAt   = DateTime.UtcNow,
                ExportedBy   = exportedBy,
                Zones        = new List<ZoneProgressSnapshot>(),
            };

            foreach (var z in preset.Zones)
            {
                var zoneSnap = new ZoneProgressSnapshot
                {
                    Name       = z.Name,
                    Status     = z.Status.ToString(),
                    AssignedTo = z.AssignedTo,
                    Clashes    = new List<ClashProgressSnapshot>(),
                };

                foreach (var c in z.Clashes)
                {
                    // Without a NavisGuid we can't re-match on import.
                    if (string.IsNullOrEmpty(c.NavisGuid)) continue;
                    // Skip untouched clashes to keep the file small.
                    if (!c.UserResolved
                        && c.ResolvedAt == null
                        && string.IsNullOrEmpty(c.ResolvedBy)
                        && string.IsNullOrEmpty(c.Notes)) continue;

                    zoneSnap.Clashes.Add(new ClashProgressSnapshot
                    {
                        NavisGuid    = c.NavisGuid,
                        UserResolved = c.UserResolved,
                        ResolvedAt   = c.ResolvedAt,
                        ResolvedBy   = c.ResolvedBy,
                        Notes        = c.Notes,
                    });
                }

                // Drop zones with no interesting state at all.
                bool zoneHasState = z.Status != ZoneStatus.NotStarted
                                    || !string.IsNullOrEmpty(z.AssignedTo)
                                    || zoneSnap.Clashes.Count > 0;
                if (zoneHasState) snap.Zones.Add(zoneSnap);
            }

            return snap;
        }

        /// <summary>
        /// Serialize the snapshot to a pretty-printed JSON file at
        /// <paramref name="path"/>. Overwrites if the file exists.
        /// </summary>
        public static void WriteToFile(ProgressSnapshot snap, string path)
        {
            if (snap == null) throw new ArgumentNullException(nameof(snap));
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Path required.", nameof(path));

            string json = JsonConvert.SerializeObject(snap, Formatting.Indented);
            File.WriteAllText(path, json);
        }

        // -----------------------------------------------------------------
        // Import
        // -----------------------------------------------------------------

        /// <summary>Read a snapshot from disk. Throws on bad JSON.</summary>
        public static ProgressSnapshot ReadFromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Path required.", nameof(path));
            string json = File.ReadAllText(path);
            return JsonConvert.DeserializeObject<ProgressSnapshot>(json)
                ?? throw new InvalidDataException("Empty or invalid snapshot file.");
        }

        /// <summary>
        /// Apply a snapshot onto a preset. Matches zones by
        /// <see cref="Zone.Name"/> and clashes by
        /// <see cref="ClashRecord.NavisGuid"/>. Returns a count of
        /// what was actually touched so the caller can surface
        /// feedback to the user. Does NOT persist - caller is
        /// responsible for the subsequent <c>ZoneRegistry.SavePreset</c>.
        /// </summary>
        public static ApplyResult Apply(ZonePreset preset, ProgressSnapshot snap)
        {
            if (preset == null) throw new ArgumentNullException(nameof(preset));
            if (snap == null) throw new ArgumentNullException(nameof(snap));

            var result = new ApplyResult
            {
                PresetIdMatched = snap.PresetId == preset.PresetId,
            };

            var zonesByName = preset.Zones
                .Where(z => !string.IsNullOrEmpty(z.Name))
                .GroupBy(z => z.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            // Flatten clashes in the live preset for O(1) NavisGuid lookup.
            var clashesByGuid = new Dictionary<string, ClashRecord>(StringComparer.OrdinalIgnoreCase);
            foreach (var z in preset.Zones)
                foreach (var c in z.Clashes)
                    if (!string.IsNullOrEmpty(c.NavisGuid) && !clashesByGuid.ContainsKey(c.NavisGuid))
                        clashesByGuid[c.NavisGuid] = c;

            foreach (var zSnap in snap.Zones ?? Enumerable.Empty<ZoneProgressSnapshot>())
            {
                if (string.IsNullOrEmpty(zSnap.Name)) continue;
                if (!zonesByName.TryGetValue(zSnap.Name, out var zone))
                {
                    result.SkippedZonesMissing++;
                    continue;
                }

                // Zone-level state.
                if (Enum.TryParse<ZoneStatus>(zSnap.Status, out var parsedStatus)
                    && zone.Status != parsedStatus)
                {
                    zone.Status = parsedStatus;
                    result.ZonesUpdated++;
                }
                if (!string.Equals(zone.AssignedTo, zSnap.AssignedTo, StringComparison.Ordinal))
                {
                    zone.AssignedTo = zSnap.AssignedTo;
                    result.ZonesUpdated++;
                }

                // Per-clash state, keyed by NavisGuid.
                foreach (var cSnap in zSnap.Clashes ?? Enumerable.Empty<ClashProgressSnapshot>())
                {
                    if (string.IsNullOrEmpty(cSnap.NavisGuid)) continue;
                    if (!clashesByGuid.TryGetValue(cSnap.NavisGuid, out var clash))
                    {
                        result.SkippedClashesMissing++;
                        continue;
                    }

                    clash.UserResolved = cSnap.UserResolved;
                    clash.ResolvedAt   = cSnap.ResolvedAt;
                    clash.ResolvedBy   = cSnap.ResolvedBy;
                    clash.Notes        = cSnap.Notes;
                    result.ClashesUpdated++;
                }
            }

            return result;
        }

        public class ApplyResult
        {
            public bool PresetIdMatched { get; set; }
            public int ZonesUpdated { get; set; }
            public int ClashesUpdated { get; set; }
            public int SkippedZonesMissing { get; set; }
            public int SkippedClashesMissing { get; set; }
        }
    }

    // =====================================================================
    // Snapshot data types (JSON-serialised as-is)
    // =====================================================================

    public class ProgressSnapshot
    {
        public int Version { get; set; }
        public Guid PresetId { get; set; }
        public string PresetName { get; set; }
        public DateTime ExportedAt { get; set; }
        public string ExportedBy { get; set; }
        public List<ZoneProgressSnapshot> Zones { get; set; } = new();
    }

    public class ZoneProgressSnapshot
    {
        public string Name { get; set; }
        public string Status { get; set; }
        public string AssignedTo { get; set; }
        public List<ClashProgressSnapshot> Clashes { get; set; } = new();
    }

    public class ClashProgressSnapshot
    {
        public string NavisGuid { get; set; }
        public bool UserResolved { get; set; }
        public DateTime? ResolvedAt { get; set; }
        public string ResolvedBy { get; set; }
        public string Notes { get; set; }
    }
}
