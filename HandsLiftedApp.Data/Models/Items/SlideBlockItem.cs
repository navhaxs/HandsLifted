using System;
using System.Xml.Serialization;

namespace HandsLiftedApp.Data.Models.Items
{
    /// <summary>
    /// A media group saved as a library file (a "slide block"). The file holds the group's content
    /// (title, loop, auto-advance timer, slides incl. hidden flags, transition duration); playlists
    /// reference it through <see cref="SlideBlockReference"/> and never contain a SlideBlockItem
    /// themselves, so it is deliberately NOT in <see cref="Playlist"/>'s XmlInclude list.
    /// The distinct XML root (and the library file extension) keeps the library scan from mistaking
    /// it for a song or an ordinary media group file.
    /// </summary>
    [XmlRoot("SlideBlock", Namespace = Constants.Namespace, IsNullable = false)]
    [Serializable]
    public class SlideBlockItem : MediaGroupItem
    {
    }
}
