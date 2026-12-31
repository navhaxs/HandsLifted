using System;
using System.Collections.Generic;

namespace HandsLiftedApp.Core.Models.UI
{
    public class MoveSlideCommand
    {
        // SlideReference

        /// <summary>The first dragged slide. Kept for single-slide senders; see <see cref="SourceSlideIndices"/>.</summary>
        public int SourceSlideIndex { get; set;}

        /// <summary>
        /// Every dragged slide's index in the source group. When null or empty the command is just
        /// <see cref="SourceSlideIndex"/>.
        /// </summary>
        public IReadOnlyList<int>? SourceSlideIndices { get; set; }
        public Guid SourceItemUUID { get; set;}

        // SlideReference

        /// <summary>The insertion gap: the slides land before the slide that is at this index right now (0..count).</summary>
        public int DestSlideIndex { get; set;}
        public Guid DestItemUUID { get; set;}

        /// <summary>
        /// When set, the slides move into a new media group inserted at this playlist index, and
        /// <see cref="DestItemUUID"/> and <see cref="DestSlideIndex"/> are ignored.
        /// </summary>
        public int? DestItemInsertIndex { get; set; }
    }
}
