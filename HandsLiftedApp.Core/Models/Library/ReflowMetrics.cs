using System;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using SkiaSharp;

namespace HandsLiftedApp.Core.Models.Library
{
    /// <summary>
    /// What <see cref="LyricReflow"/> needs to predict how far autofit will shrink a slide: a line-width measurer
    /// (pixels at the theme's full font size) plus the limits of the Stanza Body box. Mirrors <c>SongSlideSpecBuilder.ComputeAutofitSize</c>.
    /// </summary>
    public sealed record ReflowMetrics(
        Func<string, double> MeasureWidth,
        double MaxWidth,
        double MaxHeight,
        double LineHeight,
        double MinScale)
    {
        // Theme defaults (FontSize 100, LineHeightEm 1.2) with an average glyph 0.47em wide (measured from Arial lyric text).
        private const double DefaultCharWidth = 47.0;

        /// <summary>No theme available: estimate from the default theme.</summary>
        public static ReflowMetrics Default { get; } =
            new(l => l.Length * DefaultCharWidth, SongSlideSpecBuilder.MaxTextWidth, SongSlideSpecBuilder.MaxTextHeight, 120, 0.5);

        /// <summary>Lines never count as too wide. Isolates phrasing from splitting/shrink in tests.</summary>
        public static ReflowMetrics Unconstrained { get; } =
            new(l => l.Length * DefaultCharWidth, double.MaxValue, 920, 120, 0.5);

        /// <summary>Real measurements from the theme's font. A theme without autofit never shrinks, so falls back to <see cref="Default"/>.</summary>
        public static ReflowMetrics FromTheme(BaseSlideTheme theme)
        {
            var box = ThemeLayouts.Resolve(theme.ToSnapshot(), ThemeLayoutKind.Stanza).Find(PlaceholderRole.Body);
            if (box == null || box.Style.AutofitMinRatio <= 0) return Default;

            return new ReflowMetrics(
                line =>
                {
                    using var typeface = ThemeSnapshot.CreateTypeface(box.Style.FontFamily, box.Style.FontWeight,
                        box.Style.Italic);
                    using var font = new SKFont(typeface, box.FontSize);
                    return font.MeasureText(line);
                },
                box.Rect.Width,
                box.Rect.Height,
                // rounded: the snapshot holds floats
                Math.Round(box.FontSize * (double)box.LineHeightEm, 4),
                Math.Round((double)box.Style.AutofitMinRatio, 4));
        }
    }
}
