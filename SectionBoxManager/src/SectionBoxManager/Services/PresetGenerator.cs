using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using SectionBoxManager.Models;

namespace SectionBoxManager.Services
{
    /// <summary>
    /// Generates zone presets from model data (grids, levels, or manual input).
    /// This is the "recipe builder" — it creates the zone layout definition
    /// that everything else operates on.
    /// </summary>
    public static class PresetGenerator
    {
        /// <summary>
        /// Auto-generate a preset from the model's grids and levels.
        /// Creates one zone per grid bay per floor.
        /// </summary>
        public static ZonePreset FromGridsAndLevels(
            Document doc,
            string presetName,
            double xyMargin = 2.0,
            double zPadding = 1.0)
        {
            var gridAnalysis = GridService.AnalyzeGrids(doc);
            var levelPairs = LevelService.GetLevelPairs(doc);
            var gridBays = GridService.GetGridBays(gridAnalysis);

            var preset = new ZonePreset
            {
                Name = presetName,
                Description = $"Auto-generated from {gridAnalysis.Columns.Count} grids × " +
                              $"{gridAnalysis.Rows.Count} grids × {levelPairs.Count} levels",
                DefaultXYMargin = xyMargin,
                DefaultZPadding = zPadding,

                ColumnNames = gridAnalysis.Columns.Select(c => c.Name).ToList(),
                ColumnPositions = gridAnalysis.Columns.Select(c => c.Position).ToList(),
                RowNames = gridAnalysis.Rows.Select(r => r.Name).ToList(),
                RowPositions = gridAnalysis.Rows.Select(r => r.Position).ToList(),
            };

            // Build level definitions
            var allLevels = LevelService.GetAllSorted(doc);
            preset.Levels = allLevels.Select(l => new LevelDefinition
            {
                LevelId = l.Id,
                Name = l.Name,
                Elevation = l.Elevation
            }).ToList();

            // Compute master bounding box
            if (gridAnalysis.Columns.Any() && gridAnalysis.Rows.Any() && allLevels.Any())
            {
                preset.MasterMin = new XYZ(
                    gridAnalysis.Columns.First().Position - xyMargin,
                    gridAnalysis.Rows.First().Position - xyMargin,
                    allLevels.First().Elevation - zPadding);
                preset.MasterMax = new XYZ(
                    gridAnalysis.Columns.Last().Position + xyMargin,
                    gridAnalysis.Rows.Last().Position + xyMargin,
                    allLevels.Last().Elevation + zPadding);
            }

            // Snapshot the model's native-geometry bounds so the Zone
            // Map can render a spatial backdrop and the generator can
            // flag disjoint-from-model layouts upfront.
            var (modelMin, modelMax) = ModelExtentsService.Compute(doc);
            preset.ModelBoundsMin = modelMin;
            preset.ModelBoundsMax = modelMax;

            // Generate zones: one per grid bay per level pair
            foreach (var (bottom, top) in levelPairs)
            {
                foreach (var bay in gridBays)
                {
                    var zone = new Zone
                    {
                        Name = $"{bay.DisplayName}",
                        GridColumn = bay.ColumnName,
                        GridRow = bay.RowName,

                        Min = new XYZ(
                            bay.MinX - xyMargin,
                            bay.MinY - xyMargin,
                            bottom.Elevation - zPadding),
                        Max = new XYZ(
                            bay.MaxX + xyMargin,
                            bay.MaxY + xyMargin,
                            top.Elevation + zPadding),

                        XYMargin = xyMargin,
                        BottomLevelId = bottom.Id,
                        TopLevelId = top.Id,
                        BottomLevelName = bottom.Name,
                        TopLevelName = top.Name,
                        BottomElevation = bottom.Elevation,
                        TopElevation = top.Elevation,
                    };

                    preset.Zones.Add(zone);
                }
            }

            return preset;
        }

        /// <summary>
        /// Generate a preset from a single level, letting the user define the XY grid manually.
        /// Useful when grids don't exist or don't align to the partition you want.
        /// </summary>
        public static ZonePreset FromManualGrid(
            Document doc,
            string presetName,
            Level bottomLevel,
            Level topLevel,
            List<double> xDivisions,
            List<double> yDivisions,
            double xyMargin = 2.0,
            double zPadding = 1.0)
        {
            var preset = new ZonePreset
            {
                Name = presetName,
                DefaultXYMargin = xyMargin,
                DefaultZPadding = zPadding,
            };

            xDivisions.Sort();
            yDivisions.Sort();

            // Generate column/row names: A, B, C... and 1, 2, 3...
            for (int i = 0; i < xDivisions.Count; i++)
            {
                preset.ColumnNames.Add(((char)('A' + i)).ToString());
                preset.ColumnPositions.Add(xDivisions[i]);
            }
            for (int i = 0; i < yDivisions.Count; i++)
            {
                preset.RowNames.Add((i + 1).ToString());
                preset.RowPositions.Add(yDivisions[i]);
            }

            // Create zones between each pair of adjacent divisions
            for (int c = 0; c < xDivisions.Count - 1; c++)
            {
                for (int r = 0; r < yDivisions.Count - 1; r++)
                {
                    string colName = ((char)('A' + c)).ToString();
                    string rowName = (r + 1).ToString();

                    preset.Zones.Add(new Zone
                    {
                        Name = $"{colName}{rowName}",
                        GridColumn = colName,
                        GridRow = rowName,
                        Min = new XYZ(
                            xDivisions[c] - xyMargin,
                            yDivisions[r] - xyMargin,
                            bottomLevel.Elevation - zPadding),
                        Max = new XYZ(
                            xDivisions[c + 1] + xyMargin,
                            yDivisions[r + 1] + xyMargin,
                            topLevel.Elevation + zPadding),
                        XYMargin = xyMargin,
                        BottomLevelId = bottomLevel.Id,
                        TopLevelId = topLevel.Id,
                        BottomLevelName = bottomLevel.Name,
                        TopLevelName = topLevel.Name,
                        BottomElevation = bottomLevel.Elevation,
                        TopElevation = topLevel.Elevation,
                    });
                }
            }

            return preset;
        }

        /// <summary>
        /// Import existing 3D views (that already have section boxes) into a preset.
        /// Reverse-engineers the zone grid from whatever the user has already built manually.
        /// </summary>
        public static ZonePreset FromExistingViews(Document doc, string presetName)
        {
            var views = new FilteredElementCollector(doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .Where(v => v.IsSectionBoxActive && !v.IsTemplate)
                .ToList();

            var preset = new ZonePreset
            {
                Name = presetName,
                Description = $"Imported from {views.Count} existing 3D views with section boxes"
            };

            int index = 1;
            foreach (var view in views)
            {
                BoundingBoxXYZ box = view.GetSectionBox();

                // Try to find the closest levels for this section box's Z range
                Level bottomLevel = LevelService.FindByElevation(doc, box.Min.Z);
                Level topLevel = LevelService.FindByElevation(doc, box.Max.Z);

                var zone = new Zone
                {
                    Name = view.Name.StartsWith("SBM_")
                        ? view.Name.Split('_').LastOrDefault() ?? $"Zone{index}"
                        : $"Zone{index}",
                    Min = box.Min,
                    Max = box.Max,
                    ViewId = view.Id,
                    BottomLevelId = bottomLevel?.Id ?? ElementId.InvalidElementId,
                    TopLevelId = topLevel?.Id ?? ElementId.InvalidElementId,
                    BottomLevelName = bottomLevel?.Name ?? "Unknown",
                    TopLevelName = topLevel?.Name ?? "Unknown",
                    BottomElevation = bottomLevel?.Elevation ?? box.Min.Z,
                    TopElevation = topLevel?.Elevation ?? box.Max.Z,
                };

                preset.Zones.Add(zone);
                index++;
            }

            return preset;
        }
    }
}
