using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SectionBoxManager.Models;

namespace SectionBoxManager.UI.ZoneNavigator
{
    /// <summary>
    /// UserControl hosted inside the Revit dockable pane.
    /// Binds to a <see cref="NavigatorViewModel"/> for all state and commands.
    /// Code-behind only handles the few things that are awkward in pure XAML
    /// (resolving the clicked row from a ContextMenu).
    /// </summary>
    public partial class ZoneNavigatorControl : UserControl
    {
        public ZoneNavigatorControl()
        {
            InitializeComponent();
        }

        public NavigatorViewModel ViewModel => DataContext as NavigatorViewModel;

        // -----------------------------------------------------------------
        // Double-click a row → open its 3D view
        // -----------------------------------------------------------------
        private void ZonesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (ViewModel == null) return;
            if (ZonesGrid.SelectedItem is not ZoneRowViewModel row) return;
            if (ViewModel.OpenZoneCommand.CanExecute(row))
                ViewModel.OpenZoneCommand.Execute(row);
        }

        // -----------------------------------------------------------------
        // Context menu: Open View
        // -----------------------------------------------------------------
        private void OpenMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            var row = GetRowForMenu(sender);
            if (row != null && ViewModel.OpenZoneCommand.CanExecute(row))
                ViewModel.OpenZoneCommand.Execute(row);
        }

        // -----------------------------------------------------------------
        // Context menu: Status → (value)
        // -----------------------------------------------------------------
        private void StatusMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            if (sender is not MenuItem mi || mi.Tag is not ZoneStatus newStatus) return;

            var row = GetRowForMenu(sender);
            if (row == null) return;

            var tuple = Tuple.Create(row, newStatus);
            if (ViewModel.SetStatusCommand.CanExecute(tuple))
                ViewModel.SetStatusCommand.Execute(tuple);
        }

        // -----------------------------------------------------------------
        // Double-click a clash row -> jump the view to that exact point
        // -----------------------------------------------------------------
        private void ClashesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (ViewModel == null) return;
            if (ClashesGrid.SelectedItem is not ClashRowViewModel clash) return;
            if (ViewModel.JumpToClashCommand.CanExecute(clash))
                ViewModel.JumpToClashCommand.Execute(clash);
        }

        // -----------------------------------------------------------------
        // Context menu: Mark / Unmark all clashes in this zone
        // -----------------------------------------------------------------
        private void MarkClashesResolvedMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            var row = GetRowForMenu(sender);
            if (row != null && ViewModel.MarkClashesResolvedCommand.CanExecute(row))
                ViewModel.MarkClashesResolvedCommand.Execute(row);
        }

        private void MarkClashesUnresolvedMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel == null) return;
            var row = GetRowForMenu(sender);
            if (row != null && ViewModel.MarkClashesUnresolvedCommand.CanExecute(row))
                ViewModel.MarkClashesUnresolvedCommand.Execute(row);
        }

        /// <summary>
        /// Walk up the logical tree from the clicked MenuItem to its
        /// ContextMenu, then resolve the row via <c>PlacementTarget</c>.
        /// ContextMenu keeps its menu items in the logical tree even while
        /// popped up, so LogicalTreeHelper is sufficient here.
        /// </summary>
        private ZoneRowViewModel GetRowForMenu(object sender)
        {
            if (sender is not FrameworkElement fe) return null;

            ContextMenu cm = null;
            for (DependencyObject current = fe; current != null; current = LogicalTreeHelper.GetParent(current))
            {
                if (current is ContextMenu found)
                {
                    cm = found;
                    break;
                }
            }

            if (cm != null
                && cm.PlacementTarget is FrameworkElement target
                && target.DataContext is ZoneRowViewModel row)
                return row;

            // Fall back to the grid's current selection if the resolution
            // above fails (e.g. when the menu target is a cell, not a row).
            return ZonesGrid.SelectedItem as ZoneRowViewModel;
        }
    }
}
