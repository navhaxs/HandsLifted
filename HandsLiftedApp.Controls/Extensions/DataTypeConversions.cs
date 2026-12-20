using System;
using Avalonia.Layout;
using Avalonia.Media;
using HandsLiftedApp.Data.Data.Models.Types;

namespace HandsLiftedApp.Controls.Extensions
{
    /// <summary>
    /// HandsLiftedApp.Data owns its own colour/weight/alignment types (it must not reference Avalonia). These convert
    /// between them and Avalonia's. The enums share member names and numeric values (pinned by DataTypeConversionTests),
    /// so a cast is a faithful conversion.
    /// </summary>
    public static class DataTypeConversions
    {
        public static Color ToAvalonia(this ArgbColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);

        /// <summary>Null (an unset XmlColor) becomes default(Color), as the old implicit conversion did.</summary>
        public static Color ToAvalonia(this XmlColor? c) => c == null ? default : ((ArgbColor)c).ToAvalonia();

        public static ArgbColor ToArgb(this Color c) => ArgbColor.FromArgb(c.A, c.R, c.G, c.B);

        public static FontWeight ToAvalonia(this SlideFontWeight w) => (FontWeight)(int)w;
        public static SlideFontWeight ToData(this FontWeight w) => (SlideFontWeight)(int)w;

        public static FontStyle ToAvalonia(this SlideFontStyle s) => (FontStyle)(int)s;
        public static SlideFontStyle ToData(this FontStyle s) => (SlideFontStyle)(int)s;

        public static TextAlignment ToAvalonia(this SlideTextAlignment a) => (TextAlignment)(int)a;
        public static SlideTextAlignment ToData(this TextAlignment a) => (SlideTextAlignment)(int)a;

        public static VerticalAlignment ToAvalonia(this SlideVerticalAlignment a) => (VerticalAlignment)(int)a;
        public static SlideVerticalAlignment ToData(this VerticalAlignment a) => (SlideVerticalAlignment)(int)a;

        /// <summary>
        /// A comma list is stored as <c>compositefont:A, B#A, B</c> (what Avalonia printed). Parse the list part: parsing the
        /// whole string again would wrap it a second time.
        /// </summary>
        public static FontFamily ToAvalonia(this XmlFontFamily f)
        {
            const string prefix = "compositefont:";
            string text = f;
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !text.Contains("://"))
            {
                var rest = text.Substring(prefix.Length);
                var hash = rest.IndexOf('#');
                text = hash > 0 ? rest.Substring(0, hash) : rest;
            }

            return FontFamily.Parse(text);
        }
    }
}
