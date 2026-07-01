using System;
using System.IO;
using System.Reflection;
using Autodesk.Revit.UI;
using SectionBoxManager.Services;
using SectionBoxManager.UI.ZoneMap;
using SectionBoxManager.UI.ZoneNavigator;

namespace SectionBoxManager
{
    /// <summary>
    /// Revit add-in application entry point.
    /// Creates the ribbon panel with all SBM commands and registers the
    /// Zone Navigator dockable pane.
    /// </summary>
    public class App : IExternalApplication
    {
        public static string AssemblyPath => Assembly.GetExecutingAssembly().Location;

        /// <summary>
        /// Shared Revit event handler used by modeless UI (the navigator
        /// panel) to call the Revit API on the API thread.
        /// </summary>
        public static RevitEventHandler RevitEvent { get; private set; }

        /// <summary>
        /// View-model for the navigator pane. Held statically so commands
        /// can refresh it after document operations.
        /// </summary>
        public static NavigatorViewModel NavigatorViewModel { get; private set; }

        /// <summary>
        /// View-model for the Zone Map pane. Composes over
        /// <see cref="NavigatorViewModel"/> (subscribes to its Zones
        /// collection and selection / level-filter changes). Held
        /// statically for symmetry with the navigator VM.
        /// </summary>
        public static ZoneMapViewModel ZoneMapViewModel { get; private set; }

        public Result OnStartup(UIControlledApplication app)
        {
            try
            {
                // --- Modeless UI plumbing ---
                RevitEvent = new RevitEventHandler();
                NavigatorViewModel = new NavigatorViewModel(RevitEvent);
                var navigatorControl = new ZoneNavigatorControl
                {
                    DataContext = NavigatorViewModel
                };
                // Revit is a non-WPF host, so System.Windows.Application
                // .Current is null and the VM can't locate its own UI
                // dispatcher. Hand it the control's dispatcher directly.
                NavigatorViewModel.UiDispatcher = navigatorControl.Dispatcher;

                // --- Register the dockable pane BEFORE any document opens ---
                app.RegisterDockablePane(
                    ZoneNavigatorPaneProvider.PaneId,
                    ZoneNavigatorPaneProvider.Title,
                    new ZoneNavigatorPaneProvider(navigatorControl));

                // --- Zone Map pane (must be built AFTER NavigatorViewModel
                // exists because the map VM subscribes to the navigator VM
                // on construction) ---
                ZoneMapViewModel = new ZoneMapViewModel(NavigatorViewModel);
                var zoneMapControl = new ZoneMapControl
                {
                    DataContext = ZoneMapViewModel
                };
                app.RegisterDockablePane(
                    ZoneMapPaneProvider.PaneId,
                    ZoneMapPaneProvider.Title,
                    new ZoneMapPaneProvider(zoneMapControl));

                // Auto-refresh the VM whenever a document is opened.
                app.ControlledApplication.DocumentOpened += (_, __) =>
                    NavigatorViewModel.Refresh();

                // Create ribbon tab
                string tabName = "SBM";
                app.CreateRibbonTab(tabName);

                // --- GENERATE panel ---
                RibbonPanel generatePanel = app.CreateRibbonPanel(tabName, "Generate");

                generatePanel.AddItem(new PushButtonData(
                    "SBM_GeneratePreset",
                    "Generate\nPreset",
                    AssemblyPath,
                    "SectionBoxManager.Commands.GeneratePresetCommand")
                {
                    ToolTip = "Auto-generate zones from grids × levels",
                    LongDescription = "Reads all grid lines and levels in the model, " +
                        "creates a zone for each grid bay on each floor, " +
                        "and generates 3D views with section boxes.",
                });

                generatePanel.AddItem(new PushButtonData(
                    "SBM_ImportViews",
                    "Import\nExisting",
                    AssemblyPath,
                    "SectionBoxManager.Commands.ImportExistingViewsCommand")
                {
                    ToolTip = "Import existing 3D section box views into a preset",
                    LongDescription = "Finds all 3D views that already have section boxes " +
                        "and registers them as zones in a new preset.",
                });

                // --- NAVIGATE panel ---
                RibbonPanel navPanel = app.CreateRibbonPanel(tabName, "Navigate");

                navPanel.AddItem(new PushButtonData(
                    "SBM_PickFromPlan",
                    "Pick Zone\nfrom Plan",
                    AssemblyPath,
                    "SectionBoxManager.Commands.PickZoneFromPlanCommand")
                {
                    ToolTip = "Draw a rectangle in plan to create a zone",
                    LongDescription = "In a plan view, draw a rectangle to define the XY extents. " +
                        "The current level and level above define the Z bounds. " +
                        "A new 3D view with section box is created and opened.",
                });

                navPanel.AddItem(new PushButtonData(
                    "SBM_ShowNavigator",
                    "Zone\nNavigator",
                    AssemblyPath,
                    "SectionBoxManager.Commands.ShowZoneNavigatorCommand")
                {
                    ToolTip = "Open the Zone Navigator panel",
                    LongDescription = "Shows the dockable Zone Navigator listing every zone " +
                        "in the active preset. Double-click a row to open its 3D view; " +
                        "right-click to change status.",
                });

                navPanel.AddItem(new PushButtonData(
                    "SBM_ShowZoneMap",
                    "Zone\nMap",
                    AssemblyPath,
                    "SectionBoxManager.Commands.ShowZoneMapCommand")
                {
                    ToolTip = "Open the 2D birds-eye Zone Map panel",
                    LongDescription = "Shows every zone in the active preset as a rectangle " +
                        "at its real-world X/Y coordinates. Useful for large civil / site " +
                        "layouts like data-center campuses. Click to select, double-click " +
                        "to navigate the 3D view. Shares selection and level filter with " +
                        "the Zone Navigator.",
                });

                // --- COORDINATE panel ---
                RibbonPanel coordPanel = app.CreateRibbonPanel(tabName, "Coordinate");

                coordPanel.AddItem(new PushButtonData(
                    "SBM_ImportClashes",
                    "Import\nClashes",
                    AssemblyPath,
                    "SectionBoxManager.Commands.ImportClashesCommand")
                {
                    ToolTip = "Import a clash report (CSV or Navisworks XML)",
                    LongDescription = "Reads clashes from a CSV or Navisworks XML export, " +
                        "assigns each clash to every zone whose bounding box contains it, " +
                        "derives per-zone discipline counts from element names, " +
                        "and saves the result into the active preset.",
                });

                coordPanel.AddItem(new PushButtonData(
                    "SBM_ExportProgress",
                    "Export\nProgress",
                    AssemblyPath,
                    "SectionBoxManager.Commands.ExportProgressSnapshotCommand")
                {
                    ToolTip = "Save a JSON snapshot of per-zone and per-clash progress",
                    LongDescription = "Writes zone status, ownership, and per-clash " +
                        "resolution marks + notes for the active preset to a JSON file. " +
                        "Useful as a backup or to hand off progress to another workstation.",
                });

                coordPanel.AddItem(new PushButtonData(
                    "SBM_ImportProgress",
                    "Import\nProgress",
                    AssemblyPath,
                    "SectionBoxManager.Commands.ImportProgressSnapshotCommand")
                {
                    ToolTip = "Restore progress from a JSON snapshot",
                    LongDescription = "Applies a previously-exported snapshot onto the " +
                        "active preset. Zones match by name, clashes match by Navisworks " +
                        "GUID. Safe to re-run; only fields present in the snapshot are " +
                        "written back.",
                });

                coordPanel.AddItem(new PushButtonData(
                    "SBM_ExportManifest",
                    "Export\nManifest",
                    AssemblyPath,
                    "SectionBoxManager.Commands.ExportZoneManifestCommand")
                {
                    ToolTip = "Export the active preset as zone-manifest.json for ACC Datum",
                    LongDescription = "Writes the active preset to a zone-manifest.json file " +
                        "matching the ACC Datum schema — grid, levels, zones, bounds, status, " +
                        "and clash summaries. Prompts for the ACC project id / model URN, then " +
                        "you upload the file to the ACC project's /coordination/ folder so " +
                        "ACC Datum can read it and render the spatial heatmap.",
                });

                // --- EDIT panel ---
                RibbonPanel editPanel = app.CreateRibbonPanel(tabName, "Edit");

                editPanel.AddItem(new PushButtonData(
                    "SBM_SplitZone",
                    "Split\nZone",
                    AssemblyPath,
                    "SectionBoxManager.Commands.SplitZoneCommand")
                {
                    ToolTip = "Split current section box into two zones",
                    LongDescription = "Divides the active 3D view's section box in half " +
                        "along X, Y, or Z. Shrinks the active view to half A and adds " +
                        "half B as a metadata-only zone in the active preset.",
                });

                editPanel.AddItem(new PushButtonData(
                    "SBM_AlignPreset",
                    "Align\nto Model",
                    AssemblyPath,
                    "SectionBoxManager.Commands.AlignPresetToModelCommand")
                {
                    ToolTip = "Shift the preset onto the model geometry",
                    LongDescription = "Fixes 'section box shows in empty space' by " +
                        "translating every zone, clash, grid position, and level so the " +
                        "preset's center matches the model's geometric center. " +
                        "Pure translation — clash assignments and user status survive.",
                });

                editPanel.AddItem(new PushButtonData(
                    "SBM_CleanupViews",
                    "Cleanup\nViews",
                    AssemblyPath,
                    "SectionBoxManager.Commands.CleanupAutoGeneratedViewsCommand")
                {
                    ToolTip = "Delete legacy auto-generated SBM_* views",
                    LongDescription = "One-time migration for projects generated under " +
                        "the pre-v0.3 'view per zone' model. Deletes every 3D view named " +
                        "SBM_* from the Project Browser. Zone metadata is preserved; the " +
                        "shared 'SBM - Zone Navigator' working view is not touched.",
                });

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                TaskDialog.Show("SBM Error", $"Failed to initialize: {ex.Message}");
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            return Result.Succeeded;
        }
    }
}
