using System;
using Autodesk.Revit.UI;

namespace SectionBoxManager.UI.ZoneNavigator
{
    /// <summary>
    /// Registers the Zone Navigator as a Revit dockable pane.
    /// The pane docks tabbed behind the Project Browser by default and is
    /// hidden on first launch — the user reveals it via the ribbon button.
    /// </summary>
    public class ZoneNavigatorPaneProvider : IDockablePaneProvider
    {
        /// <summary>
        /// Stable GUID for the pane. Must not change across releases or
        /// Revit will treat it as a new pane and lose layout state.
        /// </summary>
        public static readonly DockablePaneId PaneId =
            new DockablePaneId(new Guid("B8C4D5E6-F7A8-4901-BCDE-2345ABCDEF01"));

        public const string Title = "Zone Navigator";

        private readonly ZoneNavigatorControl _control;

        public ZoneNavigatorPaneProvider(ZoneNavigatorControl control)
        {
            _control = control ?? throw new ArgumentNullException(nameof(control));
        }

        public void SetupDockablePane(DockablePaneProviderData data)
        {
            data.FrameworkElement = _control;
            data.InitialState = new DockablePaneState
            {
                DockPosition = DockPosition.Tabbed,
                TabBehind = DockablePanes.BuiltInDockablePanes.ProjectBrowser,
            };
            data.VisibleByDefault = false;
        }
    }
}
