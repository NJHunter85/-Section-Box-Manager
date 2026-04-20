using System;
using Autodesk.Revit.UI;

namespace SectionBoxManager.UI.ZoneMap
{
    /// <summary>
    /// <see cref="IDockablePaneProvider"/> for the 2D Zone Map panel.
    /// Mirrors <see cref="ZoneNavigator.ZoneNavigatorPaneProvider"/>
    /// with its own immutable GUID so the two panes can coexist and
    /// remember their own dock positions across Revit sessions.
    /// </summary>
    public class ZoneMapPaneProvider : IDockablePaneProvider
    {
        /// <summary>
        /// Stable pane ID. MUST NOT be regenerated across releases -
        /// Revit persists user dock-position preferences keyed on it.
        /// </summary>
        public static readonly DockablePaneId PaneId =
            new DockablePaneId(new Guid("A3F1C2D4-5E6F-4708-90AB-1234567890AB"));

        public const string Title = "Zone Map";

        private readonly ZoneMapControl _control;

        public ZoneMapPaneProvider(ZoneMapControl control)
        {
            _control = control ?? throw new ArgumentNullException(nameof(control));
        }

        public void SetupDockablePane(DockablePaneProviderData data)
        {
            data.FrameworkElement = _control;
            data.InitialState = new DockablePaneState
            {
                DockPosition = DockPosition.Tabbed,
                TabBehind = ZoneNavigator.ZoneNavigatorPaneProvider.PaneId,
            };
            data.VisibleByDefault = false;
        }
    }
}
