using Avalonia.Input;
using System;
using System.Collections.Generic;

namespace HandsLiftedApp.Controls
{
    public class SlideDragDropCustomDataFormat
    {
        public static readonly DataFormat<SlideDragDropCustomDataFormat> Format =
            DataFormat.CreateInProcessFormat<SlideDragDropCustomDataFormat>("application/xxx-avalonia-controlcatalog-custom");

        // SlideReference

        /// <summary>The first (lowest) of <see cref="SourceSlideIndices"/>.</summary>
        public int SourceSlideIndex { get; set;}

        /// <summary>Every dragged slide's index (ascending): the marked slides when a marked slide is dragged, else just the one.</summary>
        public IReadOnlyList<int> SourceSlideIndices { get; set; } = Array.Empty<int>();

        public Guid SourceItemUUID { get; set;}
    }
}
