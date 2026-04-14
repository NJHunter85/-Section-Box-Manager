using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using SectionBoxManager.Models;

namespace SectionBoxManager.UI.ZoneNavigator
{
    /// <summary>
    /// Maps <see cref="ZoneStatus"/> to a background brush for the DataGrid
    /// status column. Frozen for performance.
    /// </summary>
    public class StatusToBrushConverter : IValueConverter
    {
        private static readonly SolidColorBrush NotStarted = Freeze(Color.FromRgb(0x9A, 0x9A, 0x9A));
        private static readonly SolidColorBrush InProgress = Freeze(Color.FromRgb(0xE6, 0xB8, 0x00));
        private static readonly SolidColorBrush Complete   = Freeze(Color.FromRgb(0x2E, 0x8B, 0x57));
        private static readonly SolidColorBrush Approved   = Freeze(Color.FromRgb(0x00, 0x78, 0xD7));

        private static SolidColorBrush Freeze(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is ZoneStatus s)
            {
                return s switch
                {
                    ZoneStatus.InProgress => InProgress,
                    ZoneStatus.Complete   => Complete,
                    ZoneStatus.Approved   => Approved,
                    _                     => NotStarted,
                };
            }
            return NotStarted;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
