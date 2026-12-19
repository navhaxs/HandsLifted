using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using HandsLiftedApp.Rendering;
using SkiaSharp;

namespace HandsLiftedApp.Core.Services
{
    /// <summary>The font families a picker offers: the installed ones plus the custom fonts from the media library.</summary>
    public static class FontCatalog
    {
        private static List<string>? _installed;

        /// <summary>Installed and custom family names, de-duplicated and sorted.</summary>
        public static List<string> Families()
        {
            _installed ??= FontManager.Current.SystemFonts.Select(x => x.Name).ToList();
            return _installed
                .Concat(RenderServices.CustomFonts.Families)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x) // culture order, as the pickers always sorted
                .ToList();
        }

        /// <summary>Whether <paramref name="family"/> comes from the custom fonts folder (it wins over an installed font).</summary>
        public static bool IsCustom(string? family) =>
            !string.IsNullOrEmpty(family) && RenderServices.CustomFonts.HasFamily(family);

        /// <summary>The weights (100-900) <paramref name="family"/> has a face for.</summary>
        public static HashSet<int> Weights(string? family)
        {
            var weights = new HashSet<int>();
            if (string.IsNullOrWhiteSpace(family)) return weights;

            if (IsCustom(family))
            {
                weights.UnionWith(RenderServices.CustomFonts.WeightsOf(family!));
                return weights;
            }

            using var styleSet = SKFontManager.Default.GetFontStyles(family);
            for (var i = 0; i < (styleSet?.Count ?? 0); i++)
                weights.Add(styleSet![i].Weight);
            return weights;
        }
    }
}
