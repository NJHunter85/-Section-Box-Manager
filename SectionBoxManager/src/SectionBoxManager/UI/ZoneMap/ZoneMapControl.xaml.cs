using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SectionBoxManager.UI.ZoneMap
{
    /// <summary>
    /// Dockable-pane UserControl for the 2D zone map.
    /// WPF declarative surface handles rendering, hit-testing and
    /// tooltips. Pan + zoom are imperative (simpler than trying to
    /// express them in bindings); the VM's <see cref="MapTransform"/>
    /// holds the authoritative state and the RenderTransform on the
    /// Surface Canvas is updated whenever Transform fires Changed.
    /// </summary>
    public partial class ZoneMapControl : UserControl
    {
        private ZoneMapViewModel ViewModel => DataContext as ZoneMapViewModel;

        // Drag-pan state.
        private bool _isPanning;
        private Point _panLastScreen;
        private bool _dragStartedOnRect;

        public ZoneMapControl()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is ZoneMapViewModel oldVm)
                oldVm.Transform.Changed -= OnTransformChanged;
            if (e.NewValue is ZoneMapViewModel newVm)
            {
                newVm.Transform.Changed += OnTransformChanged;
                SyncRenderTransform();
            }
        }

        private void OnTransformChanged(object sender, EventArgs e) => SyncRenderTransform();

        /// <summary>Push the VM's transform state into the Surface Canvas's RenderTransform.</summary>
        private void SyncRenderTransform()
        {
            var t = ViewModel?.Transform;
            if (t == null) return;
            SurfaceScale.ScaleX = t.Scale;
            SurfaceScale.ScaleY = t.Scale;
            SurfaceTranslate.X = t.OffsetX;
            SurfaceTranslate.Y = t.OffsetY;
        }

        // -----------------------------------------------------------------
        // Initial fit + resize behaviour
        // -----------------------------------------------------------------

        private void ViewportHost_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            var vm = ViewModel;
            if (vm == null) return;
            // Only auto-fit the first time the viewport has a non-trivial
            // size AND we haven't fit yet. Resizing the pane after initial
            // fit preserves the user's zoom/pan.
            if (!vm.NeedsInitialFit) return;
            TryFitToExtents();
        }

        private void TryFitToExtents()
        {
            var vm = ViewModel;
            if (vm == null) return;
            var size = ViewportHost.RenderSize;
            if (size.Width < 2 || size.Height < 2) return;

            var bounds = vm.ComputeWorldBounds();
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return;

            vm.Transform.FitToExtents(size, bounds);
            vm.NeedsInitialFit = false;
        }

        // -----------------------------------------------------------------
        // Fit button + F-key
        // -----------------------------------------------------------------

        private void FitButton_Click(object sender, RoutedEventArgs e)
        {
            var vm = ViewModel;
            if (vm == null) return;
            vm.NeedsInitialFit = true; // force the next TryFitToExtents to run
            TryFitToExtents();
            Focus(); // return keyboard focus to the map surface
        }

        private void Root_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F)
            {
                FitButton_Click(sender, e);
                e.Handled = true;
            }
        }

        // -----------------------------------------------------------------
        // Per-zone click (single-click = select, double-click in XAML = open)
        //
        // We only handle MouseLeftButtonDown here: on single click we sync
        // selection (lightweight). On a second click the WPF click-count
        // reaches 2 and we route to the VM's double-click handler which
        // invokes OpenZoneCommand.
        // -----------------------------------------------------------------

        private void ZoneRect_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe) return;
            if (fe.DataContext is not ZoneMapItemViewModel item) return;
            var vm = ViewModel;
            if (vm == null) return;

            // Mark so that the viewport-level MouseDown handler doesn't
            // start a pan gesture when the user clicked a zone.
            _dragStartedOnRect = true;

            if (e.ClickCount >= 2)
                vm.HandleItemDoubleClick(item);
            else
                vm.HandleItemClick(item);

            e.Handled = true;
        }

        // -----------------------------------------------------------------
        // Pan: left-click-drag on empty viewport background
        // -----------------------------------------------------------------

        private void Viewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_dragStartedOnRect)
            {
                _dragStartedOnRect = false;
                return;
            }
            _isPanning = true;
            _panLastScreen = e.GetPosition(ViewportHost);
            ViewportHost.CaptureMouse();
            Focus(); // give keyboard focus to the map so F works
        }

        private void Viewport_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isPanning) return;
            _isPanning = false;
            ViewportHost.ReleaseMouseCapture();
        }

        private void Viewport_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_isPanning) return;
            var vm = ViewModel;
            if (vm == null) return;
            var p = e.GetPosition(ViewportHost);
            vm.Transform.PanBy(p.X - _panLastScreen.X, p.Y - _panLastScreen.Y);
            _panLastScreen = p;
        }

        // -----------------------------------------------------------------
        // Zoom: mouse wheel, anchored at cursor
        // -----------------------------------------------------------------

        private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            var vm = ViewModel;
            if (vm == null) return;
            double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
            var anchor = e.GetPosition(ViewportHost);
            vm.Transform.ZoomAt(anchor, factor);
            e.Handled = true; // keep Revit from zooming its own view behind the pane
        }
    }
}
