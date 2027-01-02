namespace HandsLiftedApp.Controls.Messages
{
    /// <summary>
    /// Where a drag over the playlist outline currently points. The slides view scrolls there once the same
    /// value has been held for a moment.
    /// </summary>
    public class DragHoverSlotMessage
    {
        /// <summary>
        /// The insertion gap (0..count: "before the item now at this index"), or the item index when
        /// <see cref="IsItem"/>. Null when the drag has ended, left, or points nowhere.
        /// </summary>
        public int? Slot { get; set; }

        /// <summary>The drag goes onto the item itself (a design) rather than into a gap.</summary>
        public bool IsItem { get; set; }
    }
}
