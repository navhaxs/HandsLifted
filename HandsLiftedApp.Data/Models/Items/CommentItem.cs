using ReactiveUI.Reactive;
using System;
using System.Xml.Serialization;
using HandsLiftedApp.Data.Data.Models.Types;


namespace HandsLiftedApp.Data.Models.Items
{
    /**
     * A section heading item 
     */
    [XmlRoot("SectionHeading", Namespace = Constants.Namespace, IsNullable = false)]
    [Serializable]
    public class CommentItem : Item
    {
        public CommentItem()
        {
            Title = "My new comment";
        }

        public XmlColor GroupColour = ArgbColor.Parse("#4d347f");

        // See SectionHeadingItem: a derived view of GroupColour, must not be XML-serialized.
        [XmlIgnore]
        public ArgbColor ItemGroupArgb { get => GroupColour; set => this.RaiseAndSetIfChanged(ref GroupColour, value); }
    }
}