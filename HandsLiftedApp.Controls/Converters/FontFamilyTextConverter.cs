using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using HandsLiftedApp.Controls.Extensions;
using HandsLiftedApp.Data.Data.Models.Types;

namespace HandsLiftedApp.Controls.Converters
{
    /// <summary>
    /// Turns a model font family (text, as <c>FontFamilyAsText</c> or <see cref="XmlFontFamily"/>) into an Avalonia
    /// <see cref="FontFamily"/> for binding a control's FontFamily. Bindings do not convert strings to FontFamily themselves.
    /// </summary>
    public class FontFamilyTextConverter : IValueConverter
    {
        public static readonly FontFamilyTextConverter Instance = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            try
            {
                return value switch
                {
                    XmlFontFamily x => x.ToAvalonia(),
                    string s when !string.IsNullOrWhiteSpace(s) => ((XmlFontFamily)s).ToAvalonia(),
                    _ => FontFamily.Default,
                };
            }
            catch (Exception)
            {
                return FontFamily.Default;
            }
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is FontFamily f ? f.ToString() : value;
        }
    }
}
