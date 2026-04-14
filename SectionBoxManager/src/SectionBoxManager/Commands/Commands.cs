using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using SectionBoxManager.Models;
using SectionBoxManager.Services;
using SectionBoxManager.Services.ClashImport;
using SectionBoxManager.UI.ZoneNavigator;

namespace SectionBoxManager.Commands
{
    /// <summary>
    /// Show the Zone Navigator dockable pane. The pane is registered at
    /// startup in <see cref="App.OnStartup"/>; this command just reveals it.
    /// </summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class ShowZoneNavigatorCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                var pane = commandData.Application.GetDockablePane(
                    ZoneNavigatorPaneProvider.PaneId);
                pane.Show();

                // Refresh from the current document every time the user shows the pane.
                App.NavigatorViewModel?.Refresh();

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = $"Could not open Zone Navigator: {ex.Message}";
                return Result.Failed;
            }
        }
    }

    /// <summary>
    /// Import a clash report (CSV or Navisworks XML export) and assign
    /// each clash to every zone whose bounding box contains it. Updates
    /// per-zone discipline counts via keyword inference on the element
    /// names. Persists the result into the active preset's Extensible
    /// Storage entity.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class ImportClashesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            // Resolve the preset to update. Prefer the navigator's current
            // selection; otherwise fall back to the first preset in storage.
            var preset = App.NavigatorViewModel?.ActivePreset
                         ?? ZoneRegistry.LoadAllPresets(doc).FirstOrDefault();
            if (preset == null)
            {
                TaskDialog.Show("Section Box Manager",
                    "No zone preset found in this document.\n\n" +
                    "Run Generate Preset or Import Existing first, " +
                    "then import clashes into the resulting preset.");
                return Result.Cancelled;
            }

            // 1. Pick the file.
            var ofd = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import Clash Report",
                Filter = "Clash reports (*.csv;*.xml)|*.csv;*.xml"
                       + "|CSV files (*.csv)|*.csv"
                       + "|Navisworks XML (*.xml)|*.xml"
                       + "|All files (*.*)|*.*",
            };
            if (ofd.ShowDialog() != true) return Result.Cancelled;

            // 2. Pick source units.
            var unitDlg = new TaskDialog("Import Clashes")
            {
                MainInstruction = "What units are the clash coordinates in?",
                MainContent = "Revit stores everything internally in feet. " +
                              "Pick the units used in the clash report so positions can be converted.",
            };
            unitDlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Feet (Revit internal)");
            unitDlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Inches");
            unitDlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Millimeters");
            unitDlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, "Meters");
            var choice = unitDlg.Show();

            ClashSourceUnit unit;
            switch (choice)
            {
                case TaskDialogResult.CommandLink1: unit = ClashSourceUnit.Feet; break;
                case TaskDialogResult.CommandLink2: unit = ClashSourceUnit.Inches; break;
                case TaskDialogResult.CommandLink3: unit = ClashSourceUnit.Millimeters; break;
                case TaskDialogResult.CommandLink4: unit = ClashSourceUnit.Meters; break;
                default: return Result.Cancelled;
            }

            var options = new ImportOptions { SourceUnit = unit };

            // 3. Pick importer by extension.
            string ext = Path.GetExtension(ofd.FileName).ToLowerInvariant();
            IClashImporter importer;
            switch (ext)
            {
                case ".csv": importer = new ClashCsvImporter(); break;
                case ".xml": importer = new ClashNavisworksXmlImporter(); break;
                default:
                    message = $"Unsupported clash file extension: {ext}";
                    return Result.Failed;
            }

            // 4. Parse.
            List<ClashRecord> clashes;
            try
            {
                clashes = importer.Import(ofd.FileName, options);
            }
            catch (Exception ex)
            {
                message = $"Failed to parse clash report: {ex.Message}";
                return Result.Failed;
            }

            if (clashes.Count == 0)
            {
                TaskDialog.Show("Section Box Manager",
                    "No clashes found in that file.\n\n" +
                    "Expected formats:\n" +
                    "  CSV — header row with columns id, description, severity, " +
                    "x, y, z, source, target, detected, resolved\n" +
                    "  XML — Navisworks Clash Detective export with <clashresult> " +
                    "nodes containing <pos3f> positions");
                return Result.Cancelled;
            }

            // 5. Assign clashes to zones and persist.
            var result = ClashAssignmentService.Apply(preset, clashes);

            using (var tx = new Transaction(doc, "SBM: Import Clash Report"))
            {
                tx.Start();
                ZoneRegistry.SavePreset(doc, preset);
                tx.Commit();
            }

            TaskDialog.Show("Section Box Manager",
                $"Imported {result.TotalClashes} clashes.\n\n" +
                $"  Assigned to at least one zone: {result.AssignedToZones}\n" +
                $"  Outside all zone bounds:       {result.UnassignedClashes}\n\n" +
                "Open the Zone Navigator and toggle Heatmap to see hot spots.");

            App.NavigatorViewModel?.Refresh();
            return Result.Succeeded;
        }
    }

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
