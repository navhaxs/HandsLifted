using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using SkiaSharp;
using ThemeSnapshot = HandsLiftedApp.Rendering.ThemeSnapshot;

namespace HandsLiftedApp.Core.Views.Designer;

/// <summary>
/// The custom slides a theme designer edits. A saved layout is edited as it is. For a layout the theme has not saved,
/// a draft is made of what the theme renders now; the theme is not touched until the draft really changes. Then the
/// draft becomes the theme's layout (the same object, so the editor showing it carries on), and if the theme had no
/// layouts at all, so do drafts of the other layouts of its type, all in one change.
/// <para>
/// A draft is only good for the theme as it was when it was made: ask <see cref="For"/> again after the theme changes
/// (an undo included), and give the editor the object it returns. UI thread only.
/// </para>
/// </summary>
public sealed class ThemeLayoutDrafts : IDisposable
{
    private readonly Dictionary<(BaseSlideTheme Theme, ThemeLayoutKind Kind), Draft> _drafts = new();

    /// <summary>The layouts a theme of this type renders from.</summary>
    public static IReadOnlyList<ThemeLayoutKind> KindsOf(SlideThemeType type) => type switch
    {
        SlideThemeType.SongTheme => new[] { ThemeLayoutKind.SongTitle, ThemeLayoutKind.Stanza },
        SlideThemeType.ScriptureTheme => new[] { ThemeLayoutKind.FirstSlide, ThemeLayoutKind.FollowingSlides },
        _ => new[] { ThemeLayoutKind.Slide },
    };

    /// <summary>The theme's saved layout of this kind, else its draft.</summary>
    public CustomSlide For(BaseSlideTheme theme, ThemeLayoutKind kind)
    {
        if (Saved(theme, kind) is { } saved)
        {
            Drop(theme, kind);
            return saved;
        }

        var key = KeyOf(theme);
        if (_drafts.TryGetValue((theme, kind), out var draft))
        {
            if (draft.Key == key) return draft.Slide;
            Drop(theme, kind);
        }

        draft = new Draft(Pristine(theme, kind), key, () => Attach(theme, kind));
        _drafts[(theme, kind)] = draft;
        return draft.Slide;
    }

    public void Dispose()
    {
        foreach (var draft in _drafts.Values) draft.Dispose();
        _drafts.Clear();
    }

    private void Drop(BaseSlideTheme theme, ThemeLayoutKind kind)
    {
        if (_drafts.Remove((theme, kind), out var draft)) draft.Dispose();
    }

    private void Attach(BaseSlideTheme theme, ThemeLayoutKind kind)
    {
        if (!_drafts.TryGetValue((theme, kind), out var edited)) return;
        if (edited.Key != KeyOf(theme) || Saved(theme, kind) != null)
        {
            // the theme has moved on since the draft was made: it must not overwrite that
            Drop(theme, kind);
            return;
        }

        var kinds = theme.LayoutSlides().All(l => l.Slide == null)
            ? KindsOf(theme.Type).Append(kind).Distinct().ToList()
            : new List<ThemeLayoutKind> { kind };

        // all the drafts are made before the first is attached, from the same theme
        var slides = kinds.ToDictionary(k => k, k => For(theme, k));
        foreach (var k in kinds) Drop(theme, k);

        CustomSlide? Of(ThemeLayoutKind k, CustomSlide? current) => slides.TryGetValue(k, out var s) ? s : current;
        theme.SetLayouts(
            Of(ThemeLayoutKind.Slide, theme.SlideLayout),
            Of(ThemeLayoutKind.SongTitle, theme.SongTitleLayout),
            Of(ThemeLayoutKind.Stanza, theme.StanzaLayout),
            Of(ThemeLayoutKind.FirstSlide, theme.FirstSlideLayout),
            Of(ThemeLayoutKind.FollowingSlides, theme.FollowingSlidesLayout));
    }

    /// <summary>
    /// Fills a layout from another of the same theme: its background and everything that is not a placeholder, with
    /// <paramref name="into"/>'s own placeholder boxes left as they are. What is in front of the source's placeholders
    /// stays in front; the rest goes behind.
    /// </summary>
    public static void CopyLayout(CustomSlide from, CustomSlide into)
    {
        static bool IsPlaceholder(SlideElement element) => element is TextElement { Role: not TextRole.None };

        var source = Clone(from).SlideElements.ToList();
        var frontmost = source.FindIndex(IsPlaceholder);
        var inFront = source.Take(Math.Max(frontmost, 0)).ToList();
        var behind = source.Skip(inFront.Count).Where(e => !IsPlaceholder(e));
        var elements = inFront.Concat(into.SlideElements.Where(IsPlaceholder)).Concat(behind).ToList();

        into.BackgroundArgb = from.BackgroundArgb;
        into.BackgroundGraphicFilePath = from.BackgroundGraphicFilePath;
        into.BackgroundOpacity = from.BackgroundOpacity;

        // compared first: emptying and refilling an unchanged draft would save it
        if (SameElements(into.SlideElements, elements)) return;
        into.SlideElements.Clear();
        foreach (var element in elements) into.SlideElements.Add(element);
    }

    private static bool SameElements(IEnumerable<SlideElement> current, IEnumerable<SlideElement> wanted)
    {
        static SlideSnapshot Of(IEnumerable<SlideElement> elements) =>
            SlideSnapshot.Of(new CustomSlide { SlideElements = new ObservableCollection<SlideElement>(elements) });

        return Of(current).Equals(Of(wanted));
    }

    private static CustomSlide Clone(CustomSlide slide)
    {
        var serializer = new XmlSerializer(typeof(CustomSlide));
        using var writer = new StringWriter();
        serializer.Serialize(writer, slide);
        using var reader = new StringReader(writer.ToString());
        return (CustomSlide)serializer.Deserialize(reader)!;
    }

    private static CustomSlide? Saved(BaseSlideTheme theme, ThemeLayoutKind kind) =>
        theme.LayoutSlides().First(l => l.Kind == kind).Slide;

    // Everything a draft is made from. LineHeight follows FontSize and LineHeightEm, but later.
    private static (SlideThemeType, string?, ThemeSnapshot) KeyOf(BaseSlideTheme theme) =>
        (theme.Type, theme.LayoutsXml, theme.ToSnapshot() with { Layouts = null, LineHeight = 0 });

    /// <summary>The draft of a layout as first shown: what the theme renders now, with sample text in the boxes.</summary>
    internal static CustomSlide Pristine(BaseSlideTheme theme, ThemeLayoutKind kind)
    {
        var slide = FromSnapshot(ThemeLayouts.Resolve(theme.ToSnapshot(), kind));
        foreach (var box in slide.SlideElements.OfType<TextElement>())
        {
            box.Text = box.Role switch
            {
                TextRole.Body => theme.Type == SlideThemeType.ScriptureTheme
                    ? ThemePreviewSpecBuilder.SampleVerseText
                    : ThemePreviewSpecBuilder.SampleLyrics,
                TextRole.Title => ThemePreviewSpecBuilder.SampleTitle,
                TextRole.Copyright => ThemePreviewSpecBuilder.SampleCopyright,
                TextRole.Header => ThemePreviewSpecBuilder.SampleVerseHeader,
                _ => box.Text,
            };
        }

        return slide;
    }

    /// <summary>A layout as a custom slide: the reverse of the theme's <c>ToSnapshot</c> mapping of a layout.</summary>
    public static CustomSlide FromSnapshot(LayoutSnapshot layout)
    {
        var slide = new CustomSlide
        {
            BackgroundArgb = ToArgb(layout.BackgroundColor),
            BackgroundGraphicFilePath = layout.BackgroundGraphicPath,
            BackgroundOpacity = layout.BackgroundOpacity,
        };

        // items are back to front; in a slide's list index 0 is frontmost
        foreach (var item in layout.Items.Reverse())
        {
            slide.SlideElements.Add(item switch
            {
                PlaceholderItem p => ToElement(p.Style, (decimal)Math.Round(p.LineHeightEm, 4), ToRole(p.Role)),
                ArtItem { Element: TextElementSnapshot t } => ToElement(t, EmOf(t), TextRole.None),
                ArtItem { Element: ImageElementSnapshot i } =>
                    new ImageElement { X = i.X, Y = i.Y, Width = i.Width, Height = i.Height, FilePath = i.FilePath },
                _ => throw new NotSupportedException($"Unknown layout item {item}"),
            });
        }

        return slide;
    }

    // rounded up, so that FontSize * em truncates back to the same pixel line height
    private static decimal EmOf(TextElementSnapshot t) => t.FontSize > 0 && t.LineHeight > 0
        ? Math.Ceiling(t.LineHeight * 100m / t.FontSize) / 100m
        : 1.2m;

    private static TextElement ToElement(TextElementSnapshot s, decimal lineHeightEm, TextRole role)
    {
        var element = new TextElement
        {
            X = s.X,
            Y = s.Y,
            Width = s.Width,
            Height = s.Height,
            Text = s.Text,
            FontFamilyAsText = s.FontFamily,
            FontWeight = (SlideFontWeight)s.FontWeight,
            Italic = s.Italic,
            Underline = s.Underline,
            FontSize = s.FontSize,
            LineHeightEm = lineHeightEm,
            TextAlignment = s.TextAlign switch
            {
                TextAlign.Left => SlideTextAlignment.Left,
                TextAlign.Right => SlideTextAlignment.Right,
                TextAlign.Justify => SlideTextAlignment.Justify,
                _ => SlideTextAlignment.Center,
            },
            VerticalAlignment = s.VerticalAlign switch
            {
                VerticalAlign.Top => SlideVerticalAlignment.Top,
                VerticalAlign.Bottom => SlideVerticalAlignment.Bottom,
                VerticalAlign.Stretch => SlideVerticalAlignment.Stretch,
                _ => SlideVerticalAlignment.Center,
            },
            ForegroundArgb = ToArgb(s.Foreground),
            BackgroundArgb = ToArgb(s.Background),
            Role = role,
        };

        if (s.Shadow is { } shadow)
        {
            element.ShadowEnabled = true;
            element.ShadowOffsetX = (decimal)shadow.OffsetX;
            element.ShadowOffsetY = (decimal)shadow.OffsetY;
            element.ShadowBlurRadius = (decimal)shadow.BlurRadius;
            element.ShadowArgb = ToArgb(shadow.Color);
        }

        if (s.AutofitMinRatio > 0)
        {
            element.AutofitEnabled = true;
            // a converted theme with a ratio of 0 has float.Epsilon here, which a decimal would round back to "off"
            element.AutofitMinFontSizeRatio = Math.Max((decimal)s.AutofitMinRatio, 0.0001m);
        }

        return element;
    }

    private static TextRole ToRole(PlaceholderRole role) => role switch
    {
        PlaceholderRole.Body => TextRole.Body,
        PlaceholderRole.Title => TextRole.Title,
        PlaceholderRole.Copyright => TextRole.Copyright,
        PlaceholderRole.Header => TextRole.Header,
        _ => TextRole.None,
    };

    private static ArgbColor ToArgb(SKColor c) => ArgbColor.FromArgb(c.Alpha, c.Red, c.Green, c.Blue);

    /// <summary>One draft, watched for its first real change.</summary>
    private sealed class Draft : IDisposable
    {
        private readonly SlideSnapshot _pristine;
        private readonly Action _changed;
        private readonly List<INotifyPropertyChanged> _elements = new();
        private ObservableCollection<SlideElement>? _collection;

        public Draft(CustomSlide slide, (SlideThemeType, string?, ThemeSnapshot) key, Action changed)
        {
            Slide = slide;
            Key = key;
            _changed = changed;
            _pristine = SlideSnapshot.Of(slide);
            slide.PropertyChanged += OnPropertyChanged;
            Hook();
        }

        public CustomSlide Slide { get; }
        public (SlideThemeType, string?, ThemeSnapshot) Key { get; }

        public void Dispose()
        {
            Slide.PropertyChanged -= OnPropertyChanged;
            Unhook();
        }

        private void Hook()
        {
            Unhook();
            _collection = Slide.SlideElements;
            _collection.CollectionChanged += OnCollectionChanged;
            foreach (var element in _collection)
            {
                element.PropertyChanged += OnPropertyChanged;
                _elements.Add(element);
            }
        }

        private void Unhook()
        {
            if (_collection != null) _collection.CollectionChanged -= OnCollectionChanged;
            foreach (var element in _elements) element.PropertyChanged -= OnPropertyChanged;
            _elements.Clear();
            _collection = null;
        }

        private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            Hook();
            Check();
        }

        private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            // derived views, recalculated later: no change of their own (LineHeightEm is a real setting)
            if (e.PropertyName != null
                && (e.PropertyName.StartsWith("Calculated", StringComparison.Ordinal)
                    || e.PropertyName == nameof(TextElement.LineHeight)))
                return;

            if (e.PropertyName == nameof(CustomSlide.SlideElements) && sender is CustomSlide) Hook();
            Check();
        }

        private void Check()
        {
            if (!SlideSnapshot.Of(Slide).Equals(_pristine)) _changed();
        }
    }
}
