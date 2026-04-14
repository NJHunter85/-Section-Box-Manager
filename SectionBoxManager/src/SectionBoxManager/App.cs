using System;
using System.IO;
using System.Reflection;
using Autodesk.Revit.UI;

namespace SectionBoxManager
{
    /// <summary>
    /// Revit add-in application entry point.
    /// Creates the ribbon panel with all SBM commands.
    /// </summary>
    public class App : IExternalApplication
    {
        public static string AssemblyPath => Assembly.GetExecutingAssembly().Location;

        public Result OnStartup(UIControlledApplication app)
        {
            try
            {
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
                        "along X, Y, or Z. Creates a new view for the second half.",
                });

                // TODO: Add Zone Navigator dockable panel registration here
                // DockablePaneId paneId = new DockablePaneId(new Guid("..."));
                // app.RegisterDockablePane(paneId, "Zone Navigator", new ZoneNavigatorPanel());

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
