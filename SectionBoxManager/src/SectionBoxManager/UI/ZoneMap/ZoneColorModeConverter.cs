using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using SectionBoxManager.Models;
using SectionBoxManager.UI.ZoneNavigator;

namespace SectionBoxManager.UI.ZoneMap
{
    /// <summary>
    /// Computes the fill brush for a zone-map rectangle based on the
    /// current <see cref="ColorMode"/>. Consumes three inputs via
    /// <see cref="IMultiValueConverter"/>:
    ///
    ///   [0] ZoneMapItemViewModel     - the item being coloured
    ///   [1] ColorMode                - selected mode on the parent VM
    ///   [2] int maxClashCount        - heatmap normalisation factor
    ///
    /// Dispatches to the existing <see cref="StatusToBrushConverter"/>
    /// for Status mode so the list pane and the map agree on colours.
    /// Replicates the heatmap gradient inline (the list's
    /// <c>ClashHeatmapBrushConverter</c> signature is tailored to the
    /// DataGrid row shading and isn't a clean reuse target here).
    /// </summary>
    public class ZoneColorModeConverter : IMultiValueConverter
    {
        private static readonly StatusToBrushConverter StatusConverter = new StatusToBrushConverter();
        private static readonly SolidColorBrush FlatFill = Freeze(new SolidColorBrush(Color.FromRgb(220, 220, 220)));
        private static readonly SolidColorBrush EmptyClashFill = Freeze(new SolidColorBrush(Color.FromRgb(230, 230, 230)));

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values == null || values.Length < 2) return FlatFill;
            if (values[0] is not ZoneMapItemViewModel item) return FlatFill;

            var mode = values[1] is ColorMode m ? m : ColorMode.ClashHeatmap;

            switch (mode)
            {
                case ColorMode.Status:
                    var status = item.Row.Model.Status;
                    return StatusConverter.Convert(status, typeof(Brush), null, culture) ?? FlatFill;

                case ColorMode.Flat:
                    return FlatFill;

                case ColorMode.ClashHeatmap:
                default:
                    int max = values.Length >= 3 && values[2] is int m3 ? m3 : 0;
                    return HeatmapBrush(item.Row.OpenClashCount, max);
            }
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();

        /// <summary>
        /// Zone fill gradient: light-gray (no clashes) to saturated red
        /// (equal to preset's max open clash count). Keeps the visual
        /// language consistent with the list's row-shading heatmap.
        /// </summary>
        private static Brush HeatmapBrush(int openClashes, int maxClashes)
        {
            if (openClashes <= 0 || maxClashes <= 0) return EmptyClashFill;

            double t = Math.Min(1.0, (double)openClashes / maxClashes);
            // Interpolate from pale (245,245,230) to saturated red (220,50,50).
            byte r = (byte)Lerp(245, 220, t);
            byte g = (byte)Lerp(245, 50, t);
            byte b = (byte)Lerp(230, 50, t);
            return Freeze(new SolidColorBrush(Color.FromRgb(r, g, b)));
        }

        private static double Lerp(double a, double b, double t) => a + (b - a) * t;

        private static SolidColorBrush Freeze(SolidColorBrush b) { b.Freeze(); return b; }
    }
}
