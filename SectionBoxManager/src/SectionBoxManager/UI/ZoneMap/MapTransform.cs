using System;
using System.Windows;

namespace SectionBoxManager.UI.ZoneMap
{
    /// <summary>
    /// World-to-screen coordinate transform for the Zone Map.
    ///
    /// World space is Revit model XY in feet with arbitrary origin and
    /// +Y pointing north. Screen space is WPF device-independent pixels
    /// with +Y pointing down - so this class embeds a Y-flip.
    ///
    /// Uniform scale (same X/Y pixels-per-foot) keeps aspect ratio; no
    /// independent axis scaling. Callers mutate state via the public
    /// API rather than setting fields directly - every change fires
    /// <see cref="Changed"/> so the control can update its
    /// <c>RenderTransform</c> and reposition child rectangles.
    /// </summary>
    public class MapTransform
    {
        /// <summary>Pixels per foot.</summary>
        public double Scale { get; private set; } = 1.0;

        /// <summary>Screen-space translation applied after scaling.</summary>
        public double OffsetX { get; private set; } = 0.0;

        /// <summary>Screen-space translation applied after scaling.</summary>
        public double OffsetY { get; private set; } = 0.0;

        /// <summary>Fires whenever Scale / Offset change.</summary>
        public event EventHandler Changed;

        private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

        // -----------------------------------------------------------------
        // Transforms
        // -----------------------------------------------------------------

        /// <summary>Convert a world (Revit) X/Y point to screen pixels.</summary>
        public Point WorldToScreen(double worldX, double worldY)
            => new Point(worldX * Scale + OffsetX, -worldY * Scale + OffsetY);

        /// <summary>Convert a screen pixel point back to world X/Y.</summary>
        public Point ScreenToWorld(Point screen)
            => new Point((screen.X - OffsetX) / Scale, -(screen.Y - OffsetY) / Scale);

        // -----------------------------------------------------------------
        // Fit / zoom / pan
        // -----------------------------------------------------------------

        /// <summary>
        /// Fit <paramref name="worldBounds"/> into <paramref name="viewport"/>
        /// with a 5% margin, aspect-locked. Origin centred.
        /// </summary>
        public void FitToExtents(Size viewport, Rect worldBounds)
        {
            if (viewport.Width <= 1 || viewport.Height <= 1) return;
            if (worldBounds.Width <= 0 || worldBounds.Height <= 0) return;

            const double margin = 0.95;
            double sx = viewport.Width / worldBounds.Width;
            double sy = viewport.Height / worldBounds.Height;
            Scale = Math.Min(sx, sy) * margin;

            double worldCenterX = worldBounds.X + worldBounds.Width / 2.0;
            double worldCenterY = worldBounds.Y + worldBounds.Height / 2.0;

            // Place the world centre at the viewport centre. Note the
            // +Y flip embedded in the OffsetY math.
            OffsetX = viewport.Width / 2.0 - worldCenterX * Scale;
            OffsetY = viewport.Height / 2.0 + worldCenterY * Scale;

            RaiseChanged();
        }

        /// <summary>
        /// Zoom by <paramref name="factor"/> while keeping the world
        /// point currently under <paramref name="screenAnchor"/> stationary.
        /// Typical use: mouse-wheel anchor = cursor position.
        /// </summary>
        public void ZoomAt(Point screenAnchor, double factor)
        {
            if (factor <= 0) return;

            var worldAnchor = ScreenToWorld(screenAnchor);
            Scale *= factor;

            // Recompute offsets so worldAnchor lands back at screenAnchor.
            OffsetX = screenAnchor.X - worldAnchor.X * Scale;
            OffsetY = screenAnchor.Y + worldAnchor.Y * Scale;

            RaiseChanged();
        }

        /// <summary>Pan by a screen-space delta (drag).</summary>
        public void PanBy(double dx, double dy)
        {
            if (dx == 0 && dy == 0) return;
            OffsetX += dx;
            OffsetY += dy;
            RaiseChanged();
        }
    }
}
