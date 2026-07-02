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
using SectionBoxManager.UI.ZoneMap;
using SectionBoxManager.UI.ZoneNavigator;

namespace SectionBoxManager.Commands
{
    /// <summary>
    /// Signature of a command body run under <see cref="CommandGuard"/>.
    /// Mirrors <see cref="IExternalCommand.Execute"/>.
    /// </summary>
    internal delegate Result CommandBody(
        ExternalCommandData commandData, ref string message, ElementSet elements);

    /// <summary>
    /// Top-level exception guard shared by every SBM command. Revit swallows
    /// most command exceptions into a generic error dialog with no trail; the
    /// guard logs the full exception to the addin log first, then converts it
    /// into a normal <see cref="Result.Failed"/> so Revit shows the message.
    /// User cancellations (Esc during a pick, etc.) stay silent.
    /// </summary>
    internal static class CommandGuard
    {
        public static Result Run(
            string commandName, CommandBody body,
            ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                var result = body(commandData, ref message, elements);
                if (result == Result.Failed)
                    Log.Error($"{commandName}: failed — {message}");
                return result;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                Log.Info($"{commandName}: cancelled by user.");
                return Result.Cancelled;
            }
            catch (Exception ex)
            {
                Log.Error($"{commandName}: unhandled exception.", ex);
                message = ex.Message;
                return Result.Failed;
            }
        }
    }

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
                Log.Error(nameof(ShowZoneNavigatorCommand) + ": failed.", ex);
                message = $"Could not open Zone Navigator: {ex.Message}";
                return Result.Failed;
            }
        }
    }

    /// <summary>
    /// Show the Zone Map dockable pane. Pane is registered at startup
    /// next to the Navigator; this command simply reveals it and nudges
    /// the shared <see cref="NavigatorViewModel"/> to refresh so the
    /// map's items repopulate from the current document's Extensible
    /// Storage state.
    /// </summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class ShowZoneMapCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                var pane = commandData.Application.GetDockablePane(
                    ZoneMapPaneProvider.PaneId);
                pane.Show();

                // Refreshing the navigator VM replays Zones from storage,
                // which the ZoneMapViewModel listens to and rebuilds from.
                App.NavigatorViewModel?.Refresh();

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = $"Could not open Zone Map: {ex.Message}";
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

            // 4b. Detect coordinate-frame mismatch. Civil / infrastructure
            // clash reports often ship in state-plane / shared coordinates
            // (values in the millions of feet) while Revit zones live in
            // project internal coordinates near origin. Without a transform,
            // every clash falls outside every zone and the import looks
            // "silent broken" with 0 assignments.
            //
            // Heuristic: if max |X|, |Y| across all parsed clashes exceeds
            // 50 000 ft the coords are almost certainly shared / survey.
            // Offer to transform via the document's ProjectLocation (which
            // maps internal <-> shared).
            double maxMag = clashes
                .Where(c => c.Location != null)
                .Select(c => Math.Max(Math.Abs(c.Location.X), Math.Abs(c.Location.Y)))
                .DefaultIfEmpty(0.0)
                .Max();

            bool transformApplied = false;
            string transformError = null;
            if (maxMag > 50_000)
            {
                try
                {
                    var projLoc = doc.ActiveProjectLocation;
                    var internalToShared = projLoc?.GetTotalTransform();
                    if (internalToShared != null && !internalToShared.IsIdentity)
                    {
                        var dlg = new TaskDialog("Section Box Manager")
                        {
                            MainInstruction = "Clash coordinates look like shared / survey coordinates.",
                            MainContent =
                                $"Max clash coordinate magnitude: {maxMag:N0} ft.\n\n" +
                                $"Revit zones are stored in project internal coordinates " +
                                $"(near origin). Without a transform, none of these clashes " +
                                $"will fall inside any zone.\n\n" +
                                $"Apply the document's shared-to-internal transform " +
                                $"(derived from ProjectLocation) before matching?",
                            CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
                            DefaultButton = TaskDialogResult.Yes,
                        };
                        var ans = dlg.Show();
                        if (ans == TaskDialogResult.Yes)
                        {
                            var sharedToInternal = internalToShared.Inverse;
                            foreach (var c in clashes)
                            {
                                if (c.Location != null)
                                    c.Location = sharedToInternal.OfPoint(c.Location);
                            }
                            transformApplied = true;
                        }
                    }
                    else
                    {
                        transformError = "Document has no non-identity ProjectLocation transform.";
                    }
                }
                catch (Exception ex)
                {
                    transformError = ex.Message;
                }
            }

            // 5. Assign clashes to zones and persist.
            var result = ClashAssignmentService.Apply(preset, clashes);

            using (var tx = new Transaction(doc, "SBM: Import Clash Report"))
            {
                tx.Start();
                ZoneRegistry.SavePreset(doc, preset);
                tx.Commit();
            }

            string preservedLine = result.PreservedUserMarks > 0
                ? $"  Preserved resolution marks:    {result.PreservedUserMarks}\n"
                : string.Empty;

            string transformLine = transformApplied
                ? "  Coordinates transformed:       shared -> internal\n"
                : (transformError != null
                    ? $"  Coordinates transform skipped: {transformError}\n"
                    : string.Empty);

            TaskDialog.Show("Section Box Manager",
                $"Imported {result.TotalClashes} clashes.\n\n" +
                $"  Assigned to at least one zone: {result.AssignedToZones}\n" +
                $"  Outside all zone bounds:       {result.UnassignedClashes}\n" +
                transformLine +
                preservedLine +
                "\nOpen the Zone Navigator and toggle Heatmap to see hot spots.");

            App.NavigatorViewModel?.Refresh();
            return Result.Succeeded;
        }
    }

    /// <summary>
    /// Write the active preset's user-mutable progress state (zone
    /// status + ownership, per-clash resolution marks + notes) to a
    /// JSON file the user picks. Belt-and-suspenders backup against
    /// Extensible Storage loss; not a replacement for the ES round-trip.
    /// </summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class ExportProgressSnapshotCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            var presets = ZoneRegistry.LoadAllPresets(doc);
            if (presets.Count == 0)
            {
                TaskDialog.Show("Section Box Manager",
                    "No presets to export. Generate or import a preset first.");
                return Result.Cancelled;
            }

            // If the Navigator has an active preset use that; otherwise
            // fall back to the first preset in the doc.
            var preset = App.NavigatorViewModel?.ActivePreset ?? presets[0];

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export Progress Snapshot",
                Filter = "JSON snapshot (*.json)|*.json|All files (*.*)|*.*",
                DefaultExt = "json",
                FileName = $"sbm-progress-{Sanitize(preset.Name)}-{DateTime.Now:yyyyMMdd-HHmm}.json",
            };
            if (dlg.ShowDialog() != true) return Result.Cancelled;

            string user = commandData.Application.Application.Username ?? Environment.UserName;
            var snap = ProgressSnapshotService.Build(preset, user);

            try { ProgressSnapshotService.WriteToFile(snap, dlg.FileName); }
            catch (Exception ex)
            {
                message = $"Failed to write snapshot: {ex.Message}";
                return Result.Failed;
            }

            int totalClashes = snap.Zones.Sum(z => z.Clashes.Count);
            TaskDialog.Show("Section Box Manager",
                $"Exported progress snapshot.\n\n" +
                $"  File:          {dlg.FileName}\n" +
                $"  Preset:        {preset.Name}\n" +
                $"  Zones w/ state: {snap.Zones.Count}\n" +
                $"  Clash marks:    {totalClashes}");

            return Result.Succeeded;
        }

        private static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "preset";
            var invalid = System.IO.Path.GetInvalidFileNameChars();
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (var ch in s) sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
            return sb.ToString();
        }
    }

    /// <summary>
    /// Export the active preset to a <c>zone-manifest.json</c> file matching the
    /// ACC Datum schema (the bridge contract between the two repos). Prompts for
    /// the ACC project id / model URN — which the Revit model can't know on its
    /// own — writes the file, and tells the user to upload it to the ACC
    /// project's <c>/coordination/</c> folder so ACC Datum can read it.
    /// </summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class ExportZoneManifestCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            var presets = ZoneRegistry.LoadAllPresets(doc);
            if (presets.Count == 0)
            {
                TaskDialog.Show("Section Box Manager",
                    "No presets to export. Generate or import a preset first.");
                return Result.Cancelled;
            }

            var preset = App.NavigatorViewModel?.ActivePreset ?? presets[0];

            // Collect the ACC-side identifiers SBM can't know on its own.
            IntPtr owner = IntPtr.Zero;
            try { owner = commandData.Application.MainWindowHandle; } catch { /* older API surface */ }

            var input = new SectionBoxManager.UI.ManifestExportDialog(preset.Name, owner);
            if (input.ShowDialog() != true) return Result.Cancelled;

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export Zone Manifest",
                Filter = "Zone manifest (*.json)|*.json|All files (*.*)|*.*",
                DefaultExt = "json",
                FileName = "zone-manifest.json",
            };
            if (dlg.ShowDialog() != true) return Result.Cancelled;

            string user = commandData.Application.Application.Username ?? Environment.UserName;
            var ctx = new ManifestExportContext
            {
                AccProjectId      = input.AccProjectId,
                ProjectName       = input.ProjectName,
                ModelUrn          = input.ModelUrn,
                RevitModelVersion = commandData.Application.Application.VersionNumber,
            };

            ZoneManifestDto manifest;
            try
            {
                manifest = ManifestExporter.Build(preset, ctx, user);
                ManifestExporter.WriteToFile(manifest, dlg.FileName);
            }
            catch (Exception ex)
            {
                message = $"Failed to write manifest: {ex.Message}";
                return Result.Failed;
            }

            TaskDialog.Show("Section Box Manager",
                $"Exported zone manifest.\n\n" +
                $"  File:   {dlg.FileName}\n" +
                $"  Preset: {preset.Name}\n" +
                $"  Zones:  {manifest.Zones.Count}\n" +
                $"  Team:   {manifest.Team.Count}\n\n" +
                $"Upload this file to the ACC project's Files section at " +
                $"/coordination/zone-manifest.json so ACC Datum can read it.");

            return Result.Succeeded;
        }
    }

    /// <summary>
    /// Restore user-mutable progress state from a JSON snapshot onto
    /// the active preset. Matches zones by name and clashes by
    /// Navisworks GUID; warns when the snapshot's PresetId doesn't
    /// match the current preset (user can proceed at their own risk).
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class ImportProgressSnapshotCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            var presets = ZoneRegistry.LoadAllPresets(doc);
            if (presets.Count == 0)
            {
                TaskDialog.Show("Section Box Manager",
                    "No preset loaded. Generate or import a preset first, then import the snapshot onto it.");
                return Result.Cancelled;
            }

            var preset = App.NavigatorViewModel?.ActivePreset ?? presets[0];

            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import Progress Snapshot",
                Filter = "JSON snapshot (*.json)|*.json|All files (*.*)|*.*",
                DefaultExt = "json",
            };
            if (dlg.ShowDialog() != true) return Result.Cancelled;

            ProgressSnapshot snap;
            try { snap = ProgressSnapshotService.ReadFromFile(dlg.FileName); }
            catch (Exception ex)
            {
                message = $"Failed to read snapshot: {ex.Message}";
                return Result.Failed;
            }

            if (snap.Version != ProgressSnapshotService.CurrentVersion)
            {
                TaskDialog.Show("Section Box Manager",
                    $"Snapshot version {snap.Version} is not supported by this addin " +
                    $"(expected version {ProgressSnapshotService.CurrentVersion}).");
                return Result.Cancelled;
            }

            if (snap.PresetId != preset.PresetId)
            {
                var proceed = TaskDialog.Show("Section Box Manager",
                    $"This snapshot was taken from a different preset:\n\n" +
                    $"  Snapshot preset: {snap.PresetName}  ({snap.PresetId})\n" +
                    $"  Current preset:  {preset.Name}  ({preset.PresetId})\n\n" +
                    $"Apply anyway? Zones are matched by name and clashes by " +
                    $"Navisworks GUID - overlap will be restored, the rest skipped.",
                    TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);
                if (proceed != TaskDialogResult.Yes) return Result.Cancelled;
            }

            var apply = ProgressSnapshotService.Apply(preset, snap);

            using (var tx = new Transaction(doc, "SBM: Import Progress Snapshot"))
            {
                tx.Start();
                ZoneRegistry.SavePreset(doc, preset);
                tx.Commit();
            }

            App.NavigatorViewModel?.Refresh();

            TaskDialog.Show("Section Box Manager",
                $"Imported progress snapshot.\n\n" +
                $"  Preset match:      {(apply.PresetIdMatched ? "yes" : "no (applied by name)")}\n" +
                $"  Zones updated:     {apply.ZonesUpdated}\n" +
                $"  Clashes updated:   {apply.ClashesUpdated}\n" +
                $"  Zones skipped:     {apply.SkippedZonesMissing}\n" +
                $"  Clashes skipped:   {apply.SkippedClashesMissing}");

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

            // Confirm with user. Under the working-view model (v0.3+) we
            // don't create a View3D per zone — zones are stored as pure
            // spatial metadata in Extensible Storage and navigated via the
            // shared "SBM - Zone Navigator" view. So the preview text talks
            // about zones, not views.
            int totalZones = gridAnalysis.TotalBays * levelPairs.Count;
            TaskDialogResult confirm = TaskDialog.Show("Section Box Manager",
                $"Ready to generate zone preset:\n\n" +
                $"  Grid bays: {gridAnalysis.TotalBays} " +
                $"({gridAnalysis.ColumnCount} cols x {gridAnalysis.RowCount} rows)\n" +
                $"  Floor levels: {levelPairs.Count}\n" +
                $"  Total zones: {totalZones}\n\n" +
                $"Zones are stored as metadata; no 3D views are created.\n" +
                $"Open the Zone Navigator and click a zone to view it.\n\n" +
                $"Continue?",
                TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);

            if (confirm != TaskDialogResult.Yes) return Result.Cancelled;

            // Generate preset metadata (pure computation, no document mutation).
            var preset = PresetGenerator.FromGridsAndLevels(doc, "Auto Preset");

            // Sanity check: do the grid-derived zones actually overlap
            // the model's native geometry in plan? If not, the user
            // has a coordinate-frame mismatch (linked-file origin,
            // project-base/survey-point offset, or grids imported at
            // a stale reference). Warn before saving so they can
            // investigate instead of wondering why "jump to zone"
            // shows an empty section box floating in space.
            if (preset.MasterMin != null && preset.MasterMax != null
                && preset.ModelBoundsMin != null && preset.ModelBoundsMax != null
                && ModelExtentsService.IsDisjointXY(
                    preset.MasterMin, preset.MasterMax,
                    preset.ModelBoundsMin, preset.ModelBoundsMax))
            {
                var warn = new TaskDialog("Section Box Manager — Coordinate Mismatch")
                {
                    MainInstruction = "Zones do not overlap the model geometry.",
                    MainContent =
                        "The grid-derived zone extents are in a different region of space " +
                        "than the model's native geometry. Section boxes generated from " +
                        "this preset will clip empty space, not the building.\n\n" +
                        $"Zone extents (XY):   {FmtXY(preset.MasterMin)} to {FmtXY(preset.MasterMax)}\n" +
                        $"Model extents (XY):  {FmtXY(preset.ModelBoundsMin)} to {FmtXY(preset.ModelBoundsMax)}\n\n" +
                        "Common causes: linked-file origin offset, project-base vs survey-point " +
                        "mismatch, or grids copied from a different reference.\n\n" +
                        "Save the preset anyway? You can open the Zone Map to see the " +
                        "model outline vs. the zone layout and diagnose from there.",
                    CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
                    DefaultButton = TaskDialogResult.No,
                };
                if (warn.Show() != TaskDialogResult.Yes) return Result.Cancelled;
            }

            // Persist the preset. Small, fast transaction regardless of
            // zone count — we only write one Extensible Storage entity.
            using (Transaction tx = new Transaction(doc, "SBM: Generate Zone Preset"))
            {
                tx.Start();
                ZoneRegistry.SavePreset(doc, preset);
                tx.Commit();
            }

            // Refresh the Navigator so the user can see the new zones.
            App.NavigatorViewModel?.Refresh();

            TaskDialog.Show("Section Box Manager",
                $"Created preset with {preset.Zones.Count} zones.\n" +
                $"Open the Zone Navigator panel and click a zone to view it.");

            return Result.Succeeded;
        }

        private static string FmtXY(XYZ p) => p == null
            ? "(null)"
            : $"({p.X:N0}, {p.Y:N0})";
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

            // Working-view model: don't create a new View3D per pick -
            // retarget the shared "SBM - Zone Navigator" view to this zone's
            // bounds. If the Navigator has an active preset loaded, append
            // the zone to it so it appears as a row for later navigation.
            View3D workingView;
            var activePreset = App.NavigatorViewModel?.ActivePreset;
            using (Transaction tx = new Transaction(doc, "SBM: Pick Zone from Plan"))
            {
                tx.Start();
                workingView = ViewFactory.GetWorkingViewForZone(doc, zone);

                if (activePreset != null)
                {
                    activePreset.Zones.Add(zone);
                    ZoneRegistry.SavePreset(doc, activePreset);
                }
                tx.Commit();
            }

            uidoc.ActiveView = workingView;
            // Reframe the camera so the section box fills the screen
            // (Revit keeps the default isometric camera on SetSectionBox).
            try
            {
                var uiView = uidoc.GetOpenUIViews()
                    .FirstOrDefault(uv => uv.ViewId == workingView.Id);
                uiView?.ZoomToFit();
            }
            catch { /* best-effort polish */ }
            App.NavigatorViewModel?.Refresh();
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
    /// Split the current 3D view's section box in half, retarget the view
    /// to half A, and (under the working-view model) append a metadata-only
    /// Zone for half B to the active preset. No new View3D is created;
    /// the user can navigate to half B later via the Navigator.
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

            var activePreset = App.NavigatorViewModel?.ActivePreset;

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

                // Shrink the active view's section box to half A in place.
                var halfABox = new BoundingBoxXYZ { Min = minA, Max = maxA, Enabled = true };
                view3d.SetSectionBox(halfABox);

                // Half B becomes a metadata-only Zone. No View3D created -
                // the user navigates to it via the Navigator, which will
                // retarget the shared working view.
                var dummyLevel = LevelService.FindByElevation(doc, minB.Z);
                var zoneB = new Zone
                {
                    Name = $"Split_{DateTime.Now:HHmmss}",
                    Min = minB,
                    Max = maxB,
                    BottomLevelName = dummyLevel?.Name ?? "Unknown",
                    TopLevelName = "Split",
                };

                if (activePreset != null)
                {
                    activePreset.Zones.Add(zoneB);
                    ZoneRegistry.SavePreset(doc, activePreset);
                }

                tx.Commit();
            }

            App.NavigatorViewModel?.Refresh();
            return Result.Succeeded;
        }
    }

    /// <summary>
    /// Shift the active preset's zones, master bounds, grid positions,
    /// levels, and all clash locations by a uniform translation so the
    /// aggregate lands on top of the model's native geometry.
    ///
    /// Purpose: fix the "section box shows in empty space" class of
    /// problems that happens when grids were imported / placed in a
    /// coordinate frame offset from where the building geometry
    /// actually lives (linked-file origins, base/survey point
    /// mismatches). Running this aligns the abstract preset with the
    /// concrete geometry without forcing a full regenerate (so clash
    /// assignments and user status / notes survive).
    ///
    /// The translation is computed from center-to-center of zone
    /// MasterMin/Max vs. <see cref="ModelExtentsService.Compute"/>.
    /// Pure translation — no rotation, no scale — because the issue
    /// is always a plain offset in practice.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class AlignPresetToModelCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            var preset = App.NavigatorViewModel?.ActivePreset
                         ?? ZoneRegistry.LoadAllPresets(doc).FirstOrDefault();
            if (preset == null)
            {
                TaskDialog.Show("Section Box Manager",
                    "No preset loaded. Generate or import a preset first.");
                return Result.Cancelled;
            }

            if (preset.MasterMin == null || preset.MasterMax == null)
            {
                TaskDialog.Show("Section Box Manager",
                    "Active preset has no master bounds (generated under an older version?). " +
                    "Regenerate to populate them, or align manually.");
                return Result.Cancelled;
            }

            var (modelMin, modelMax) = ModelExtentsService.Compute(doc);
            if (modelMin == null || modelMax == null)
            {
                TaskDialog.Show("Section Box Manager",
                    "Could not sample model geometry. The project has no walls, floors, " +
                    "roofs, columns, or structural framing to reference.");
                return Result.Cancelled;
            }

            // Pure translation: move the zones' center onto the model's.
            var zoneCenter  = (preset.MasterMin + preset.MasterMax) * 0.5;
            var modelCenter = (modelMin + modelMax) * 0.5;
            var delta = modelCenter - zoneCenter;

            // Short-circuit if the preset is already aligned within one
            // foot in every axis. Avoids a no-op save + a pointless
            // "aligned" toast.
            if (Math.Abs(delta.X) < 1.0 && Math.Abs(delta.Y) < 1.0 && Math.Abs(delta.Z) < 1.0)
            {
                TaskDialog.Show("Section Box Manager",
                    "Preset is already aligned with the model (delta < 1 ft on every axis). " +
                    "No changes needed.");
                return Result.Cancelled;
            }

            int totalClashes = preset.Zones.Sum(z => z.Clashes?.Count ?? 0);
            var confirm = new TaskDialog("Section Box Manager — Align Preset to Model")
            {
                MainInstruction = "Align preset zones to model geometry?",
                MainContent =
                    $"Current zone center:  ({zoneCenter.X:N2}, {zoneCenter.Y:N2}, {zoneCenter.Z:N2}) ft\n" +
                    $"Model center:         ({modelCenter.X:N2}, {modelCenter.Y:N2}, {modelCenter.Z:N2}) ft\n" +
                    $"Translation to apply: ({delta.X:N2}, {delta.Y:N2}, {delta.Z:N2}) ft\n\n" +
                    $"Shifts {preset.Zones.Count} zones, {totalClashes} clashes, " +
                    $"{preset.ColumnPositions.Count}x{preset.RowPositions.Count} grid positions, " +
                    $"and {preset.Levels.Count} levels.\n\n" +
                    "User status, ownership, and per-clash resolution marks are preserved.\n\n" +
                    "Continue?",
                CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
                DefaultButton = TaskDialogResult.No,
            };
            if (confirm.Show() != TaskDialogResult.Yes) return Result.Cancelled;

            // Translate everything spatial. XY/Z components of delta are
            // applied per-axis to scalars (column X, row Y, level Z).
            foreach (var zone in preset.Zones)
            {
                if (zone.Min != null) zone.Min = zone.Min + delta;
                if (zone.Max != null) zone.Max = zone.Max + delta;
                zone.BottomElevation += delta.Z;
                zone.TopElevation    += delta.Z;
                if (zone.Clashes != null)
                    foreach (var c in zone.Clashes)
                        if (c.Location != null)
                            c.Location = c.Location + delta;
            }
            preset.MasterMin = preset.MasterMin + delta;
            preset.MasterMax = preset.MasterMax + delta;
            for (int i = 0; i < preset.ColumnPositions.Count; i++)
                preset.ColumnPositions[i] += delta.X;
            for (int i = 0; i < preset.RowPositions.Count; i++)
                preset.RowPositions[i] += delta.Y;
            foreach (var lvl in preset.Levels)
                lvl.Elevation += delta.Z;

            // Stamp the (unchanged) model bounds so older presets carry
            // them forward after the align - lets the Zone Map render
            // the backdrop from the preset without recomputing.
            preset.ModelBoundsMin = modelMin;
            preset.ModelBoundsMax = modelMax;

            using (Transaction tx = new Transaction(doc, "SBM: Align Preset to Model"))
            {
                tx.Start();
                ZoneRegistry.SavePreset(doc, preset);
                tx.Commit();
            }

            App.NavigatorViewModel?.Refresh();

            TaskDialog.Show("Section Box Manager",
                $"Aligned preset '{preset.Name}' to model geometry.\n" +
                $"Translated {preset.Zones.Count} zones by " +
                $"({delta.X:N2}, {delta.Y:N2}, {delta.Z:N2}) ft.");

            return Result.Succeeded;
        }
    }

    /// <summary>
    /// Delete every legacy auto-generated SBM view from the Project Browser.
    /// Matches views whose name starts with <c>SBM_</c> (underscore), so
    /// the shared <c>SBM - Zone Navigator</c> working view is
    /// preserved. Zone metadata in Extensible Storage is untouched -
    /// cleanup is purely cosmetic and non-destructive.
    ///
    /// Intended as a one-time migration for projects that were generated
    /// under the pre-v0.3 "view per zone" model and now have hundreds of
    /// stale SBM_* views cluttering the browser.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class CleanupAutoGeneratedViewsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            Document doc = commandData.Application.ActiveUIDocument.Document;

            var stale = ViewFactory.FindAutoGeneratedViews(doc);
            if (stale.Count == 0)
            {
                TaskDialog.Show("Section Box Manager",
                    "No auto-generated SBM views found.\n\n" +
                    "Looking for 3D views whose name starts with 'SBM_'.");
                return Result.Cancelled;
            }

            var confirm = TaskDialog.Show("Section Box Manager - Cleanup",
                $"Found {stale.Count} auto-generated SBM view(s).\n\n" +
                $"These will be deleted from the Project Browser. Zone metadata " +
                $"in Extensible Storage is not affected - you can still navigate " +
                $"to every zone via the Zone Navigator.\n\n" +
                $"Continue?",
                TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);

            if (confirm != TaskDialogResult.Yes) return Result.Cancelled;

            // Clear stale ViewIds on zones across every preset in the document.
            // Do this in the same transaction so a rollback leaves presets
            // consistent with the views that actually exist.
            var presets = ZoneRegistry.LoadAllPresets(doc);
            var staleIds = new HashSet<ElementId>(stale.Select(v => v.Id));

            int zonesCleared = 0;
            foreach (var preset in presets)
            {
                foreach (var zone in preset.Zones)
                {
                    if (zone.ViewId != null && staleIds.Contains(zone.ViewId))
                    {
                        zone.ViewId = ElementId.InvalidElementId;
                        zonesCleared++;
                    }
                }
            }

            using (Transaction tx = new Transaction(doc, "SBM: Cleanup Auto-Generated Views"))
            {
                tx.Start();
                doc.Delete(stale.Select(v => v.Id).ToList());
                foreach (var preset in presets)
                    ZoneRegistry.SavePreset(doc, preset);
                tx.Commit();
            }

            App.NavigatorViewModel?.Refresh();

            TaskDialog.Show("Section Box Manager - Cleanup",
                $"Deleted {stale.Count} view(s).\n" +
                $"Cleared ViewId on {zonesCleared} zone(s) across {presets.Count} preset(s).");

            return Result.Succeeded;
        }
    }
}
