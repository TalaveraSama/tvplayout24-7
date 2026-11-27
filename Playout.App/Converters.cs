using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Playout
{
    /// <summary>Convierte bool a Visibility (True = Visible, False = Collapsed).</summary>
    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool b)
                return b ? Visibility.Visible : Visibility.Collapsed;
            return Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => value is Visibility v && v == Visibility.Visible;
    }

    /// <summary>Invierte un valor booleano.</summary>
    public sealed class InverseBoolConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is bool b && !b;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => value is bool b && !b;
    }

    /// <summary>Convierte el valor de un Slider (0-1) a ancho de barra de progreso.</summary>
    public sealed class SliderWidthConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length < 3) return 0d;
            if (values[0] is double value &&
                values[1] is double minimum &&
                values[2] is double maximum &&
                values[3] is double actualWidth)
            {
                if (maximum <= minimum) return 0d;
                var ratio = (value - minimum) / (maximum - minimum);
                return Math.Max(0, ratio * actualWidth);
            }
            return 0d;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Convierte segundos a formato HH:mm:ss:ff (frames a 25fps).</summary>
    public sealed class TimecodeConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double seconds)
            {
                var ts = TimeSpan.FromSeconds(seconds);
                var frames = (int)((ts.TotalSeconds - Math.Floor(ts.TotalSeconds)) * 25);
                return $"{ts.Hours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}:{frames:D2}";
            }
            if (value is TimeSpan ts2)
            {
                var frames = (int)((ts2.TotalSeconds - Math.Floor(ts2.TotalSeconds)) * 25);
                return $"{ts2.Hours:D2}:{ts2.Minutes:D2}:{ts2.Seconds:D2}:{frames:D2}";
            }
            return "00:00:00:00";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Convierte segundos a formato HH:mm:ss.</summary>
    public sealed class DurationConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double seconds)
                return TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss");
            if (value is TimeSpan ts)
                return ts.ToString(@"hh\:mm\:ss");
            return "--:--:--";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Convierte un estado de playlist a color de fondo.</summary>
    public sealed class StatusToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var status = value?.ToString() ?? "";
            return status switch
            {
                "OnAir" => Application.Current.TryFindResource("StatusLive") ?? System.Windows.Media.Brushes.Red,
                "Preparing" => Application.Current.TryFindResource("StatusPreview") ?? System.Windows.Media.Brushes.Orange,
                "Ready" => Application.Current.TryFindResource("StatusReady") ?? System.Windows.Media.Brushes.Green,
                "Aired" => System.Windows.Media.Brushes.Gray,
                "Skipped" => System.Windows.Media.Brushes.DarkGray,
                "Interrupted" => System.Windows.Media.Brushes.OrangeRed,
                "Absent" => System.Windows.Media.Brushes.DarkRed,
                _ => System.Windows.Media.Brushes.Transparent
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Convierte bool a color de estado (para indicadores LED).</summary>
    public sealed class BoolToStatusBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool b)
                return b
                    ? Application.Current.TryFindResource("StatusLive") ?? System.Windows.Media.Brushes.Red
                    : Application.Current.TryFindResource("StatusIdle") ?? System.Windows.Media.Brushes.Gray;
            return Application.Current.TryFindResource("StatusIdle") ?? System.Windows.Media.Brushes.Gray;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Convierte porcentaje (0-100) a ancho para barra de progreso.</summary>
    public sealed class PercentToWidthConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double p && parameter is double maxWidth)
            {
                var clamped = Math.Clamp(p, 0, 100);
                return (clamped / 100.0) * maxWidth;
            }
            return 0d;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Convierte un valor numérico a string formateado.</summary>
    public sealed class NumericFormatConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double d && parameter is string format)
                return d.ToString(format, culture);
            if (value is int i && parameter is string fmt)
                return i.ToString(fmt, culture);
            if (value is float f && parameter is string fm)
                return f.ToString(fm, culture);
            return value?.ToString() ?? "";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}