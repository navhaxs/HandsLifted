using System;
using System.Collections.Generic;
using System.Linq;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.SlideElement;

namespace HandsLiftedApp.Core.Utils
{
    public static class CustomSlidePaths
    {
        /// <summary>Every file path a custom slide holds: its background and its image elements.</summary>
        public static IEnumerable<(Func<string?> Get, Action<string?> Set)> Slots(CustomSlide slide)
        {
            yield return (() => slide.BackgroundGraphicFilePath, v => slide.BackgroundGraphicFilePath = v);
            foreach (var image in slide.SlideElements.OfType<ImageElement>())
            {
                var element = image;
                yield return (() => element.FilePath, v => element.FilePath = v ?? "");
            }
        }
    }
}
