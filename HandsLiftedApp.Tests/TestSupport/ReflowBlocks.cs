using System.Linq;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;

namespace HandsLiftedApp.Tests.TestSupport;

// A slide block's worth of slides for the reflow tests: one Body box per slide, on a group with its own history.
internal static class ReflowBlocks
{
    internal sealed class Group : MediaGroupItem, IUndoScope
    {
        public UndoStack UndoStack { get; } = new();
    }

    internal static Group Block(params string[] texts)
    {
        var group = new Group();
        foreach (var text in texts)
        {
            var slide = new CustomSlide();
            slide.SlideElements.Add(new TextElement
                { Role = TextRole.Body, Text = text, X = 10, Y = 10, Width = 800, Height = 400, FontSize = 90 });
            group.Items.Add(new MediaGroupItem.SlideItem { SlideData = slide });
        }

        return group;
    }

    internal static CustomSlide Slide(Group g, int i) => ((MediaGroupItem.SlideItem)g.Items[i]).SlideData;
    internal static TextElement Box(Group g, int i) => SlideReflow.MainBox(g.Items[i])!;
    internal static string[] Texts(Group g) => g.Items.Select((_, i) => Box(g, i).Text).ToArray();
}
