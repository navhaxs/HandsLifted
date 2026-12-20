using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using HandsLiftedApp.Controls.Extensions;
using HandsLiftedApp.Data.Data.Models.Types;

namespace HandsLiftedApp.Controls.Converters
{
    /// <summary>
    /// Two-way bridge between the data models' <see cref="ArgbColor"/> and Avalonia's <see cref="Color"/>, for binding a
    /// model colour to a ColorPicker (Color) or a brush.
    /// </summary>
    public class ArgbToColorConverter : IValueConverter
    {
        public static readonly ArgbToColorConverter Instance = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value switch
            {
                ArgbColor c => c.ToAvalonia(),
                XmlColor x => x.ToAvalonia(),
                _ => value,
            };
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is Color c ? c.ToArgb() : value;
        }
    }
}
