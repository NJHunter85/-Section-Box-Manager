using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionBoxManager.Services
{
    /// <summary>
    /// Queries and resolves levels from the Revit document.
    /// Stateless — every method takes a Document parameter.
    /// </summary>
    public static class LevelService
    {
        /// <summary>
        /// Get all levels sorted by elevation (lowest first).
        /// </summary>
        public static List<Level> GetAllSorted(Document doc)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();
        }

        /// <summary>
        /// Get the next level above the given level by elevation.
        /// Returns null if this is the topmost level.
        /// </summary>
        public static Level GetAbove(Document doc, Level current)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .Where(l => l.Elevation > current.Elevation + 0.01)
                .OrderBy(l => l.Elevation)
                .FirstOrDefault();
        }

        /// <summary>
        /// Get the next level below the given level.
        /// Returns null if this is the bottommost level.
        /// </summary>
        public static Level GetBelow(Document doc, Level current)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .Where(l => l.Elevation < current.Elevation - 0.01)
                .OrderByDescending(l => l.Elevation)
                .FirstOrDefault();
        }

        /// <summary>
        /// Get all consecutive level pairs (bottom, top) defining each story.
        /// </summary>
        public static List<(Level Bottom, Level Top)> GetLevelPairs(Document doc)
        {
            var levels = GetAllSorted(doc);
            var pairs = new List<(Level, Level)>();

            for (int i = 0; i < levels.Count - 1; i++)
                pairs.Add((levels[i], levels[i + 1]));

            return pairs;
        }

        /// <summary>
        /// Find a level by name (case-insensitive).
        /// </summary>
        public static Level FindByName(Document doc, string name)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .FirstOrDefault(l => l.Name.Equals(name, System.StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Find the level closest to a given elevation.
        /// </summary>
        public static Level FindByElevation(Document doc, double elevation)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => System.Math.Abs(l.Elevation - elevation))
                .FirstOrDefault();
        }
    }
}
