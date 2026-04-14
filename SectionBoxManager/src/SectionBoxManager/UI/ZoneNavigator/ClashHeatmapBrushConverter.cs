using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace SectionBoxManager.UI.ZoneNavigator
{
    /// <summary>
    /// Paints a DataGrid row background based on the row's open clash
    /// count, normalized against the preset's max.
    /// Binding inputs (in order):
    ///   [0] open clash count (int)
    ///   [1] max clash count across the preset (int)
    ///   [2] heatmap mode enabled (bool)
    /// Returns <see cref="Brushes.Transparent"/> when heatmap mode is off
    /// or there is no clash data.
    /// </summary>
    public class ClashHeatmapBrushConverter : IMultiValueConverter
    {
        private static readonly SolidColorBrush Clear = Freeze(Colors.Transparent);

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values == null || values.Length < 3) return Clear;
            if (values[2] is not bool isHeatmap || !isHeatmap) return Clear;

            int count = values[0] is int c ? c : 0;
            int max   = values[1] is int m ? m : 0;
            if (max <= 0 || count <= 0) return Clear;

            double t = Math.Min(1.0, (double)count / max);

            // Light red (t=0) → saturated red (t=1), alpha-blended so the
            // row text remains readable over the default white background.
            byte r = 255;
            byte g = (byte)(230 - (t * 180));  // 230 → 50
            byte b = (byte)(230 - (t * 180));
            byte a = (byte)( 40 + (t * 140));  // 40 → 180 alpha

            return Freeze(Color.FromArgb(a, r, g, b));
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();

        private static SolidColorBrush Freeze(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }
}
