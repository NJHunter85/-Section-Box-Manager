using System;
using System.Collections.Generic;
using System.Linq;
using SectionBoxManager.Models;

namespace SectionBoxManager.Services.ClashImport
{
    /// <summary>
    /// Pure heuristics over parsed clash coordinates. Extracted from
    /// <c>ImportClashesCommand</c> so the logic is unit-testable without
    /// a Revit session.
    /// </summary>
    public static class CoordinateHeuristics
    {
        /// <summary>
        /// Plan-coordinate magnitude above which clash positions are almost
        /// certainly shared / survey (state-plane) coordinates rather than
        /// Revit project-internal coordinates near the origin.
        /// </summary>
        public const double SharedCoordinateThresholdFeet = 50_000;

        /// <summary>
        /// Largest |X| or |Y| across all located clashes, in feet.
        /// Zero when the list is empty or no clash has a location.
        /// </summary>
        public static double MaxPlanMagnitude(IEnumerable<ClashRecord> clashes)
        {
            if (clashes == null) return 0.0;
            return clashes
                .Where(c => c.Location != null)
                .Select(c => Math.Max(Math.Abs(c.Location.X), Math.Abs(c.Location.Y)))
                .DefaultIfEmpty(0.0)
                .Max();
        }

        /// <summary>
        /// True when the clash coordinates look like shared / survey
        /// coordinates (see <see cref="SharedCoordinateThresholdFeet"/>).
        /// Civil / infrastructure clash reports often ship in state-plane
        /// coordinates (values in the millions of feet) while Revit zones
        /// live in project internal coordinates near origin — without a
        /// transform, every clash falls outside every zone and the import
        /// looks "silent broken" with 0 assignments.
        /// </summary>
        public static bool LooksLikeSharedCoordinates(IEnumerable<ClashRecord> clashes)
            => MaxPlanMagnitude(clashes) > SharedCoordinateThresholdFeet;
    }
}
