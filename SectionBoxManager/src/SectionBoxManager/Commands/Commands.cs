using System;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using SectionBoxManager.Models;
using SectionBoxManager.Services;

namespace SectionBoxManager.Commands
{
    /// <summary>
    /// Generate a zone preset from the model's grids and levels.
    /// This is typically the first command a user runs.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class GeneratePresetCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            // Check if grids exist
            var gridAnalysis = GridService.AnalyzeGrids(doc);
            if (gridAnalysis.TotalBays == 0)
            {
                TaskDialog.Show("Section Box Manager",
                    "No grid lines found in the model.\n\n" +
                    "The preset generator needs at least 2 grids in each direction " +
                    "to define zone boundaries.\n\n" +
                    "Add grids first, or use the Manual Preset command.");
                return Result.Cancelled;
            }

            var levelPairs = LevelService.GetLevelPairs(doc);
            if (levelPairs.Count == 0)
            {
                TaskDialog.Show("Section Box Manager",
                    "Need at least 2 levels to define floor-to-floor zones.");
                return Result.Cancelled;
            }

            // Confirm with user
            int totalZones = gridAnalysis.TotalBays * levelPairs.Count;
            TaskDialogResult confirm = TaskDialog.Show("Section Box Manager",
                $"Ready to generate zone preset:\n\n" +
                $"  Grid bays: {gridAnalysis.TotalBays} " +
                $"({gridAnalysis.ColumnCount} cols × {gridAnalysis.RowCount} rows)\n" +
                $"  Floor levels: {levelPairs.Count}\n" +
                $"  Total zones: {totalZones}\n\n" +
                $"This will create {totalZones} 3D views with section boxes.\n" +
                $"Continue?",
                TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);

            if (confirm != TaskDialogResult.Yes) return Result.Cancelled;

            // Generate preset
            var preset = PresetGenerator.FromGridsAndLevels(doc, "Auto Preset");

            // Create all views and save the preset
            using (Transaction tx = new Transaction(doc, "SBM: Generate Zone Preset"))
            {
                tx.Start();
                ViewFactory.CreateViewsForPreset(doc, preset);
                ZoneRegistry.SavePreset(doc, preset);
                tx.Commit();
            }

            TaskDialog.Show("Section Box Manager",
                $"Created {preset.Zones.Count} zone views.\n" +
                $"Open the Zone Navigator panel to manage them.");

            return Result.Succeeded;
        }
    }

    /// <summary>
    /// Draw a rectangle in plan view → create a section box view.
    /// Zones created this way are added to the active preset.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class PickZoneFromPlanCommand : IExternalCommand
    {
        private const double XY_MARGIN = 2.0;
        private const double Z_PADDING = 1.0;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc.Document;

            if (doc.ActiveView is not ViewPlan planView)
            {
                TaskDialog.Show("Section Box Manager",
                    "Run this command from a Plan View.\n" +
                    "The active level defines the vertical bounds.");
                return Result.Cancelled;
            }

            Level bottomLevel = planView.GenLevel;
            if (bottomLevel == null)
            {
                message = "Could not determine the level for this plan view.";
                return Result.Failed;
            }

            Level topLevel = LevelService.GetAbove(doc, bottomLevel);
            double zMin = bottomLevel.Elevation - Z_PADDING;
            double zMax = (topLevel?.Elevation ?? bottomLevel.Elevation + 20.0) + Z_PADDING;

            // Pick rectangle
            PickedBox picked;
            try
            {
                picked = uidoc.Selection.PickBox(
                    PickBoxStyle.Directional,
                    "Draw a rectangle for the zone area");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }

            XYZ min = new XYZ(
                Math.Min(picked.Min.X, picked.Max.X) - XY_MARGIN,
                Math.Min(picked.Min.Y, picked.Max.Y) - XY_MARGIN,
                zMin);
            XYZ max = new XYZ(
                Math.Max(picked.Min.X, picked.Max.X) + XY_MARGIN,
                Math.Max(picked.Min.Y, picked.Max.Y) + XY_MARGIN,
                zMax);

            // Create zone and view
            var zone = new Zone
            {
                Name = $"Pick_{DateTime.Now:HHmmss}",
                Min = min,
                Max = max,
                BottomLevelId = bottomLevel.Id,
                TopLevelId = topLevel?.Id ?? ElementId.InvalidElementId,
                BottomLevelName = bottomLevel.Name,
                TopLevelName = topLevel?.Name ?? "Roof",
                BottomElevation = bottomLevel.Elevation,
                TopElevation = topLevel?.Elevation ?? bottomLevel.Elevation + 20.0,
            };

            View3D newView;
            using (Transaction tx = new Transaction(doc, "SBM: Create Zone from Plan"))
            {
                tx.Start();
                newView = ViewFactory.CreateViewForZone(doc, zone);
                tx.Commit();
            }

            uidoc.ActiveView = newView;
            return Result.Succeeded;
        }
    }

    /// <summary>
    /// Import all existing 3D section box views into a new preset.
    /// Useful for retroactively managing views created with BX or manually.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class ImportExistingViewsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            var preset = PresetGenerator.FromExistingViews(doc, "Imported Views");

            if (preset.Zones.Count == 0)
            {
                TaskDialog.Show("Section Box Manager",
                    "No 3D views with active section boxes found.");
                return Result.Cancelled;
            }

            using (Transaction tx = new Transaction(doc, "SBM: Import Existing Views"))
            {
                tx.Start();
                ZoneRegistry.SavePreset(doc, preset);
                tx.Commit();
            }

            TaskDialog.Show("Section Box Manager",
                $"Imported {preset.Zones.Count} existing views into preset '{preset.Name}'.");

            return Result.Succeeded;
        }
    }

    /// <summary>
    /// Open a specific zone view by name or ID.
    /// Called from the WPF navigator panel.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class OpenZoneCommand : IExternalCommand
    {
        // Set by the panel before invoking
        public static ElementId TargetViewId { get; set; }

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (TargetViewId == null || TargetViewId == ElementId.InvalidElementId)
            {
                message = "No target view specified.";
                return Result.Failed;
            }

            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            var view = uidoc.Document.GetElement(TargetViewId) as View3D;

            if (view == null)
            {
                message = "Target view not found.";
                return Result.Failed;
            }

            uidoc.ActiveView = view;
            return Result.Succeeded;
        }
    }

    /// <summary>
    /// Split the current view's section box into two zones.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class SplitZoneCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            if (doc.ActiveView is not View3D view3d || !view3d.IsSectionBoxActive)
            {
                TaskDialog.Show("Section Box Manager",
                    "Run from a 3D view with an active section box.");
                return Result.Cancelled;
            }

            BoundingBoxXYZ box = view3d.GetSectionBox();

            TaskDialog dlg = new TaskDialog("Split Zone");
            dlg.MainContent = "Split along which axis?";
            dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Split X (East/West)");
            dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Split Y (North/South)");
            dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Split Z (Up/Down)");

            TaskDialogResult result = dlg.Show();

            using (Transaction tx = new Transaction(doc, "SBM: Split Zone"))
            {
                tx.Start();

                double overlap = 1.0; // 1' overlap at the seam
                XYZ minA, maxA, minB, maxB;

                switch (result)
                {
                    case TaskDialogResult.CommandLink1:
                        double midX = (box.Min.X + box.Max.X) / 2;
                        minA = box.Min; maxA = new XYZ(midX + overlap, box.Max.Y, box.Max.Z);
                        minB = new XYZ(midX - overlap, box.Min.Y, box.Min.Z); maxB = box.Max;
                        break;
                    case TaskDialogResult.CommandLink2:
                        double midY = (box.Min.Y + box.Max.Y) / 2;
                        minA = box.Min; maxA = new XYZ(box.Max.X, midY + overlap, box.Max.Z);
                        minB = new XYZ(box.Min.X, midY - overlap, box.Min.Z); maxB = box.Max;
                        break;
                    case TaskDialogResult.CommandLink3:
                        double midZ = (box.Min.Z + box.Max.Z) / 2;
                        minA = box.Min; maxA = new XYZ(box.Max.X, box.Max.Y, midZ + overlap);
                        minB = new XYZ(box.Min.X, box.Min.Y, midZ - overlap); maxB = box.Max;
                        break;
                    default:
                        tx.RollBack();
                        return Result.Cancelled;
                }

                // Resize original to half A
                ViewFactory.UpdateViewForZone(doc, new Zone { ViewId = view3d.Id, Min = minA, Max = maxA });

                // Create new view for half B
                var dummyLevel = LevelService.FindByElevation(doc, minB.Z);
                var zoneB = new Zone
                {
                    Name = $"Split_{DateTime.Now:HHmmss}",
                    Min = minB,
                    Max = maxB,
                    BottomLevelName = dummyLevel?.Name ?? "Unknown",
                    TopLevelName = "Split",
                };
                ViewFactory.CreateViewForZone(doc, zoneB);

                tx.Commit();
            }

            return Result.Succeeded;
        }
    }
}
