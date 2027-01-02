using System;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;

namespace HandsLiftedApp.Core.Views.Editors;

/// <summary>
/// Element actions of the custom slide editor, kept free of UI so they can be tested.
/// Index 0 of <see cref="CustomSlide.SlideElements"/> is the frontmost element.
/// </summary>
public static class SlideElementCommands
{
    private const int DuplicateOffset = 20;

    /// <summary>Copies the element (XML round trip, so every style comes along), offsets it and puts it directly in front of the source.</summary>
    public static SlideElement? Duplicate(CustomSlide slide, SlideElement source)
    {
        var index = slide.SlideElements.IndexOf(source);
        if (index < 0) return null;

        var serializer = new XmlSerializer(typeof(SlideElement));
        SlideElement? copy;
        using (var writer = new StringWriter())
        {
            serializer.Serialize(writer, source);
            using var reader = new StringReader(writer.ToString());
            copy = serializer.Deserialize(reader) as SlideElement;
        }
        if (copy == null) return null;
        // a copy is the user's own: the next "Apply theme" leaves it alone
        copy.FromTheme = false;
        // a slide has at most one box per role
        if (copy is TextElement text) text.Role = TextRole.None;

        copy.X = Math.Max(0, Math.Min(source.X + DuplicateOffset, slide.SlideWidth - copy.Width));
        copy.Y = Math.Max(0, Math.Min(source.Y + DuplicateOffset, slide.SlideHeight - copy.Height));
        slide.SlideElements.Insert(index, copy);
        return copy;
    }

    /// <summary>Gives a box a placeholder role, taking it from any other box: a slide has at most one box per role.</summary>
    public static void SetRole(CustomSlide slide, TextElement element, TextRole role)
    {
        if (role != TextRole.None)
            foreach (var other in slide.SlideElements.OfType<TextElement>())
            {
                if (ReferenceEquals(other, element) || other.Role != role) continue;
                // one with text in it is the user's from now on: without its role, "Apply theme" would remove it
                if (other.Text.Length > 0) other.FromTheme = false;
                other.Role = TextRole.None;
            }

        // as is a box they give a role
        element.FromTheme = false;
        element.Role = role;
    }

    /// <summary>Marks (or unmarks) a slide's body box.</summary>
    public static void SetBody(CustomSlide slide, TextElement element, bool body) =>
        SetRole(slide, element, body ? TextRole.Body : TextRole.None);

    public static bool Delete(CustomSlide slide, SlideElement? element)
        => element != null && slide.SlideElements.Remove(element);

    /// <summary>Moves the element one step toward the front (index 0).</summary>
    public static bool BringForward(CustomSlide slide, SlideElement element)
    {
        var index = slide.SlideElements.IndexOf(element);
        if (index <= 0) return false;
        slide.SlideElements.Move(index, index - 1);
        return true;
    }

    /// <summary>Moves the element one step toward the back (end of the list).</summary>
    public static bool SendBackward(CustomSlide slide, SlideElement element)
    {
        var index = slide.SlideElements.IndexOf(element);
        if (index < 0 || index >= slide.SlideElements.Count - 1) return false;
        slide.SlideElements.Move(index, index + 1);
        return true;
    }

    /// <summary>Moves the element in front of everything else (index 0).</summary>
    public static bool BringToFront(CustomSlide slide, SlideElement element)
    {
        var index = slide.SlideElements.IndexOf(element);
        if (index <= 0) return false;
        slide.SlideElements.Move(index, 0);
        return true;
    }

    /// <summary>Moves the element behind everything else (end of the list).</summary>
    public static bool SendToBack(CustomSlide slide, SlideElement element)
    {
        var index = slide.SlideElements.IndexOf(element);
        if (index < 0 || index >= slide.SlideElements.Count - 1) return false;
        slide.SlideElements.Move(index, slide.SlideElements.Count - 1);
        return true;
    }

    public static bool Nudge(SlideElement? element, int dx, int dy)
    {
        if (element == null) return false;
        element.X += dx;
        element.Y += dy;
        return true;
    }

    /// <summary>
    /// Starting box for a new text element. The model's own 100x100 default only fits "Te" at the default 90pt
    /// font size, so a freshly added box would look broken.
    /// </summary>
    public const int DefaultTextWidth = 1200;
    public const int DefaultTextHeight = 300;

    public static TextElement AddText(CustomSlide slide)
    {
        // No fill: the model's purple default matches a new slide's colour, so it only showed once a theme changed it.
        // Set here rather than on the model, so that loading existing slides is unaffected.
        var element = new TextElement
        {
            Text = "Text", Width = DefaultTextWidth, Height = DefaultTextHeight,
            BackgroundArgb = ArgbColor.Transparent
        };
        AddCentred(slide, element);
        return element;
    }

    public static ImageElement AddImage(CustomSlide slide)
    {
        var element = new ImageElement();
        AddCentred(slide, element);
        return element;
    }

    private static void AddCentred(CustomSlide slide, SlideElement element)
    {
        element.X = slide.SlideWidth / 2 - element.Width / 2;
        element.Y = slide.SlideHeight / 2 - element.Height / 2;
        slide.SlideElements.Insert(0, element);
    }
}
