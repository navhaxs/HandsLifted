using System;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using HandsLiftedApp.Controls.Extensions;
using HandsLiftedApp.Data.Data.Models.Types;

namespace HandsLiftedApp.Controls.Converters
{
    public class SafeFontWeightConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is XmlFontWeight fw)
            {
                if ((int)fw == 0)
                {
                    return new XmlFontWeight();
                }
                return value;
            }
            if (value is int)
            {
                return Math.Max(100, (int)value);
            }
            return FontWeight.Normal;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (targetType == typeof(XmlFontWeight) && value is FontWeight fontWeight)
            {
                return new XmlFontWeight(fontWeight.ToData());
            }
            if (targetType == typeof(XmlFontWeight) && value is XmlFontWeight)
            {
                return value;
            }
            if (targetType == typeof(FontWeight) && value is FontWeight)
            {
                return value;
            }
            if (targetType == typeof(FontWeight) && value == null)
            {
                return FontWeight.Normal;
            }
            // try
            // {
            //     return FontWeight.TryParse(value);
            // }
            // catch (Exception)
            // {
            // }
            return FontWeight.Normal;
        }
    }
}