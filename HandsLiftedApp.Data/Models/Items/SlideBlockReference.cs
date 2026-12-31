using System;
using System.Xml.Serialization;

namespace HandsLiftedApp.Data.Models.Items
{
    /// <summary>
    /// A playlist item that references a library <see cref="SlideBlockItem"/> by <see cref="SlideBlockId"/>
    /// rather than embedding its slides. As with <see cref="SongItemReference"/>, <c>Item.UUID</c> is this
    /// playlist item's own identity (navigation, drag-reorder, undo) and <see cref="SlideBlockId"/> is the
    /// separate key that resolves against the slide block index at runtime, so duplicating a reference
    /// keeps what it points at but gets a fresh playlist-item identity.
    /// </summary>
    [XmlRoot("SlideBlockReference", Namespace = Constants.Namespace, IsNullable = false)]
    [Serializable]
    public class SlideBlockReference : Item
    {
        public Guid SlideBlockId { get; set; }
    }
}
