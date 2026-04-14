using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace SectionBoxManager.Services
{
    /// <summary>
    /// Reads Revit grid lines and produces partition boundaries.
    /// Separates grids into X-running and Y-running sets based on direction.
    /// </summary>
    public static class GridService
    {
        /// <summary>
        /// Analyze all grids in the document and return sorted X and Y partition lines.
        /// X-grids define column boundaries, Y-grids define row boundaries.
        /// </summary>
        public static GridAnalysis AnalyzeGrids(Document doc)
        {
            var grids = new FilteredElementCollector(doc)
                .OfClass(typeof(Grid))
                .Cast<Grid>()
                .ToList();

            var xGrids = new List<(string Name, double Position)>();
            var yGrids = new List<(string Name, double Position)>();

            foreach (var grid in grids)
            {
                if (grid.Curve is not Line line) continue;

                XYZ dir = line.Direction.Normalize();

                // Grid running in X direction → defines a Y boundary (row separator)
                // Grid running in Y direction → defines an X boundary (column separator)
                if (Math.Abs(dir.X) > Math.Abs(dir.Y))
                    yGrids.Add((grid.Name, line.Origin.Y));
                else
                    xGrids.Add((grid.Name, line.Origin.X));
            }

            return new GridAnalysis
            {
                Columns = xGrids.OrderBy(g => g.Position).ToList(),
                Rows = yGrids.OrderBy(g => g.Position).ToList()
            };
        }

        /// <summary>
        /// Generate grid bay rectangles from grid analysis.
        /// Each bay is the area between two adjacent column grids and two adjacent row grids.
        /// </summary>
        public static List<GridBay> GetGridBays(GridAnalysis analysis)
        {
            var bays = new List<GridBay>();

            for (int c = 0; c < analysis.Columns.Count - 1; c++)
            {
                for (int r = 0; r < analysis.Rows.Count - 1; r++)
                {
                    bays.Add(new GridBay
                    {
                        ColumnName = analysis.Columns[c].Name,
                        RowName = analysis.Rows[r].Name,
                        DisplayName = $"{analysis.Columns[c].Name}{analysis.Rows[r].Name}",
                        MinX = analysis.Columns[c].Position,
                        MaxX = analysis.Columns[c + 1].Position,
                        MinY = analysis.Rows[r].Position,
                        MaxY = analysis.Rows[r + 1].Position
                    });
                }
            }

            return bays;
        }
    }

    public class GridAnalysis
    {
        public List<(string Name, double Position)> Columns { get; set; } = new();
        public List<(string Name, double Position)> Rows { get; set; } = new();

        public int ColumnCount => Math.Max(0, Columns.Count - 1);
        public int RowCount => Math.Max(0, Rows.Count - 1);
        public int TotalBays => ColumnCount * RowCount;
    }

    public class GridBay
    {
        public string ColumnName { get; set; }
        public string RowName { get; set; }
        public string DisplayName { get; set; }
        public double MinX { get; set; }
        public double MaxX { get; set; }
        public double MinY { get; set; }
        public double MaxY { get; set; }

        public double Width => MaxX - MinX;
        public double Depth => MaxY - MinY;
    }
}
