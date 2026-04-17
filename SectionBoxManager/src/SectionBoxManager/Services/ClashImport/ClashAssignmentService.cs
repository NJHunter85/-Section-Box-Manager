using System;
using System.Collections.Generic;
using System.Linq;
using SectionBoxManager.Models;

namespace SectionBoxManager.Services.ClashImport
{
    /// <summary>
    /// Assigns imported clashes to zones in a preset, based on spatial
    /// containment. A clash whose point lies inside N zones is added to
    /// all N — because zones can overlap by the preset's XY margin, a
    /// boundary clash will show up for both detailers on either side.
    /// </summary>
    public static class ClashAssignmentService
    {
        /// <summary>
        /// Replace the preset's clash and discipline data with a fresh
        /// assignment from the supplied clashes. Mutates the preset in
        /// place — the caller is responsible for persisting it.
        /// </summary>
        public static AssignmentResult Apply(ZonePreset preset, IEnumerable<ClashRecord> clashes)
        {
            var result = new AssignmentResult();
            if (preset == null) return result;

            var list = clashes?.ToList() ?? new List<ClashRecord>();
            result.TotalClashes = list.Count;

            // Snapshot user-mutable clash state (resolution marks + notes)
            // keyed by stable NavisGuid BEFORE we wipe the per-zone lists.
            // Re-applied after reassignment below so work done in
            // previous sessions doesn't vanish on re-import.
            var userState = new Dictionary<string, (bool UserResolved, DateTime? ResolvedAt, string ResolvedBy, string Notes)>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var z in preset.Zones)
            {
                foreach (var c in z.Clashes)
                {
                    if (string.IsNullOrEmpty(c.NavisGuid)) continue;
                    if (!c.UserResolved
                        && c.ResolvedAt == null
                        && string.IsNullOrEmpty(c.ResolvedBy)
                        && string.IsNullOrEmpty(c.Notes))
                        continue;
                    userState[c.NavisGuid] = (c.UserResolved, c.ResolvedAt, c.ResolvedBy, c.Notes);
                }
            }

            // Re-apply preserved user state onto each incoming ClashRecord
            // BEFORE assignment, so the same ClashRecord instance that
            // lands in one or more zones carries the user data forward.
            foreach (var c in list)
            {
                if (string.IsNullOrEmpty(c.NavisGuid)) continue;
                if (userState.TryGetValue(c.NavisGuid, out var prior))
                {
                    c.UserResolved = prior.UserResolved;
                    c.ResolvedAt   = prior.ResolvedAt;
                    c.ResolvedBy   = prior.ResolvedBy;
                    c.Notes        = prior.Notes;
                }
            }
            result.PreservedUserMarks = userState.Count;

            // Start from a clean slate so re-imports don't accumulate stale
            // data. Zone-level ownership / view / status is untouched.
            foreach (var z in preset.Zones)
            {
                z.Clashes.Clear();
                z.DisciplineStatuses.Clear();
            }

            foreach (var c in list)
            {
                if (c.Location == null)
                {
                    result.UnassignedClashes++;
                    continue;
                }

                var containing = preset.Zones.Where(z => z.ContainsPoint(c.Location)).ToList();
                if (containing.Count == 0)
                {
                    result.UnassignedClashes++;
                    continue;
                }

                foreach (var z in containing)
                {
                    z.Clashes.Add(c);
                    BumpDisciplines(z, c);
                }
                result.AssignedToZones++;
            }

            return result;
        }

        /// <summary>
        /// Increment the per-zone discipline counters based on the
        /// clash. Prefers the enclosing Navisworks clash-test name
        /// (most reliable signal on typical exports) and falls back
        /// to source/target element name inference. If the two sides
        /// resolve to different disciplines, both counters are bumped.
        /// </summary>
        private static void BumpDisciplines(Zone z, ClashRecord c)
        {
            var (sd, td) = DisciplineInference.InferPair(
                c.SourceElement, c.TargetElement, c.TestName);
            Bump(z, sd);
            if (sd != td) Bump(z, td);
        }

        private static void Bump(Zone z, string discipline)
        {
            if (string.IsNullOrEmpty(discipline) || discipline == "Unknown") return;

            var existing = z.DisciplineStatuses.FirstOrDefault(d => d.Discipline == discipline);
            if (existing == null)
            {
                z.DisciplineStatuses.Add(new DisciplineStatus
                {
                    Discipline = discipline,
                    ClashCount = 1,
                    Status     = ZoneStatus.InProgress,
                });
            }
            else
            {
                existing.ClashCount++;
            }
        }
    }

    /// <summary>
    /// Summary of a clash assignment run. <see cref="AssignedToZones"/> is
    /// the number of input clashes that landed in at least one zone, not
    /// the sum of per-zone assignments (which can be larger because of
    /// overlap).
    /// </summary>
    public class AssignmentResult
    {
        public int TotalClashes { get; set; }
        public int AssignedToZones { get; set; }
        public int UnassignedClashes { get; set; }

        /// <summary>
        /// Number of user-resolution marks preserved from the previous
        /// state into the new assignment via stable NavisGuid. Surfaced
        /// in the import-complete dialog so the user knows their
        /// progress carried over.
        /// </summary>
        public int PreservedUserMarks { get; set; }
    }
}
