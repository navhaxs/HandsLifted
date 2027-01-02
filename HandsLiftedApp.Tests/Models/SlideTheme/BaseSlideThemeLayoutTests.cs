using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Serialization;
using Avalonia.Threading;
using DynamicData.Binding;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Tests.TestSupport;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;

namespace HandsLiftedApp.Tests.Models.SlideTheme;

[TestClass]
public class BaseSlideThemeLayoutTests
{
    private static Task Run(Action body) => DispatcherTestThread.Run(() =>
    {
        body();
        return Task.CompletedTask;
    });

    private static CustomSlide Layout(string text, TextRole role = TextRole.Body)
    {
        var slide = new CustomSlide
        {
            BackgroundArgb = ArgbColor.Parse("#102030"),
            BackgroundGraphicFilePath = "Images/bg.png",
            BackgroundOpacity = 70,
        };
        slide.SlideElements.Add(new TextElement
        {
            Text = text, Role = role, X = 11, Y = 22, Width = 333, Height = 444, FontSize = 55,
            FontFamilyAsText = "Arial", FontWeight = SlideFontWeight.Bold, Italic = true, Underline = true,
            LineHeightEm = 1.35M, TextAlignment = SlideTextAlignment.Right,
            VerticalAlignment = SlideVerticalAlignment.Bottom, ForegroundArgb = ArgbColor.Parse("#ff0000"),
            BackgroundArgb = ArgbColor.Transparent, ShadowEnabled = true, ShadowOffsetX = 3, ShadowOffsetY = 4,
            ShadowBlurRadius = 5, ShadowArgb = ArgbColor.Parse("#00ff00"), AutofitEnabled = true,
            AutofitMinFontSizeRatio = 0.7M,
        });
        slide.SlideElements.Add(new ImageElement { FilePath = "Images/logo.png", X = 1, Y = 2, Width = 30, Height = 40 });
        return slide;
    }

    private static BaseSlideTheme ThemeWithAllLayouts()
    {
        var theme = new BaseSlideTheme
        {
            Name = "Layouts",
            SlideLayout = Layout("slide"),
            SongTitleLayout = Layout("title", TextRole.Title),
            StanzaLayout = Layout("stanza"),
            FirstSlideLayout = Layout("header", TextRole.Header),
            FollowingSlidesLayout = Layout("following"),
        };
        Dispatcher.UIThread.RunJobs();
        return theme;
    }

    private static CustomSlide?[] LayoutsOf(BaseSlideTheme t) =>
        new[] { t.SlideLayout, t.SongTitleLayout, t.StanzaLayout, t.FirstSlideLayout, t.FollowingSlidesLayout };

    private static TextElement Box(CustomSlide? slide) => (TextElement)slide!.SlideElements[0];

    private static void AssertAllLayouts(BaseSlideTheme theme)
    {
        CollectionAssert.AreEqual(new[] { "slide", "title", "stanza", "header", "following" },
            LayoutsOf(theme).Select(l => Box(l).Text).ToArray());

        var layout = theme.SongTitleLayout!;
        Assert.AreEqual(ArgbColor.Parse("#102030"), layout.BackgroundArgb);
        Assert.AreEqual("Images/bg.png", layout.BackgroundGraphicFilePath);
        Assert.AreEqual(70, layout.BackgroundOpacity);
        Assert.AreEqual(2, layout.SlideElements.Count);

        var box = Box(layout);
        Assert.AreEqual(TextRole.Title, box.Role);
        Assert.AreEqual((11, 22, 333, 444), (box.X, box.Y, box.Width, box.Height));
        Assert.AreEqual(55, box.FontSize);
        Assert.AreEqual("Arial", box.FontFamilyAsText);
        Assert.AreEqual(SlideFontWeight.Bold, box.FontWeight);
        Assert.IsTrue(box.Italic);
        Assert.IsTrue(box.Underline);
        Assert.AreEqual(1.35M, box.LineHeightEm);
        Assert.AreEqual(SlideTextAlignment.Right, box.TextAlignment);
        Assert.AreEqual(SlideVerticalAlignment.Bottom, box.VerticalAlignment);
        Assert.AreEqual(ArgbColor.Parse("#ff0000"), box.ForegroundArgb);
        Assert.AreEqual(ArgbColor.Transparent, box.BackgroundArgb);
        Assert.IsTrue(box.ShadowEnabled);
        Assert.AreEqual((3M, 4M, 5M), (box.ShadowOffsetX, box.ShadowOffsetY, box.ShadowBlurRadius));
        Assert.AreEqual(ArgbColor.Parse("#00ff00"), box.ShadowArgb);
        Assert.IsTrue(box.AutofitEnabled);
        Assert.AreEqual(0.7M, box.AutofitMinFontSizeRatio);

        var image = (ImageElement)layout.SlideElements[1];
        Assert.AreEqual("Images/logo.png", image.FilePath);
        Assert.AreEqual((1, 2, 30, 40), (image.X, image.Y, image.Width, image.Height));
    }

    private static byte[] Xml(BaseSlideTheme theme)
    {
        Assert.IsTrue(SlideThemeXmlSerializer.TrySerializeToBytes(theme, out var bytes));
        return bytes;
    }

    private static BaseSlideTheme FromXml(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        Assert.IsTrue(SlideThemeXmlSerializer.TryDeserialize(stream, out var theme));
        Dispatcher.UIThread.RunJobs();
        return theme!;
    }

    [TestMethod]
    public Task ThemeWithoutLayouts_WritesNothingAboutThem() => Run(() =>
    {
        var theme = new BaseSlideTheme { Name = "Old" };
        Dispatcher.UIThread.RunJobs();

        var loaded = FromXml(Xml(theme));

        Assert.IsTrue(LayoutsOf(loaded).All(l => l == null));
        Assert.IsNull(loaded.LayoutsXml);
        Assert.IsFalse(Encoding.UTF8.GetString(Xml(loaded)).Contains("Layout"));
        var json = JsonConvert.SerializeObject(loaded);
        Assert.IsFalse(json.Contains("Layout"), json);
        Assert.IsNull(JsonConvert.DeserializeObject<BaseSlideTheme>(json)!.LayoutsXml);
    });

    [TestMethod]
    public Task Layouts_RoundTripThroughThemeXml() => Run(() =>
    {
        var theme = ThemeWithAllLayouts();

        var loaded = FromXml(Xml(theme));

        AssertAllLayouts(loaded);
        CollectionAssert.AreEqual(Xml(theme), Xml(loaded));
    });

    [TestMethod]
    public Task Layouts_RoundTripThroughAppStateJson() => Run(() =>
    {
        var preferences = new AppPreferencesViewModel { DefaultTheme = ThemeWithAllLayouts() };

        var json = JsonConvert.SerializeObject(preferences);
        var loaded = JsonConvert.DeserializeObject<AppPreferencesViewModel>(json)!;
        Dispatcher.UIThread.RunJobs();

        AssertAllLayouts(loaded.DefaultTheme);
        Assert.AreEqual(preferences.DefaultTheme.LayoutsXml, loaded.DefaultTheme.LayoutsXml);
    });

    [TestMethod]
    public Task UnreadableLayoutsInJson_DoNotStopTheThemeLoading() => Run(() =>
    {
        var loaded = JsonConvert.DeserializeObject<BaseSlideTheme>("{\"Name\":\"Broken\",\"Layouts\":\"<nope\"}")!;

        Assert.AreEqual("Broken", loaded.Name);
        Assert.IsTrue(LayoutsOf(loaded).All(l => l == null));
    });

    [TestMethod]
    public Task Layouts_RoundTripThroughPlaylistXml() => Run(() =>
    {
        var playlist = new Playlist();
        playlist.Designs.Add(ThemeWithAllLayouts());
        var serializer = new XmlSerializer(typeof(Playlist));
        using var stream = new MemoryStream();
        serializer.Serialize(stream, playlist);
        stream.Position = 0;

        var loaded = (Playlist)serializer.Deserialize(stream)!;
        Dispatcher.UIThread.RunJobs();

        AssertAllLayouts(loaded.Designs.Single());
    });

    [TestMethod]
    public Task CopyFrom_MakesIndependentCopies() => Run(() =>
    {
        var source = ThemeWithAllLayouts();
        var copy = new BaseSlideTheme();

        copy.CopyFrom(source);

        AssertAllLayouts(copy);
        foreach (var (a, b) in LayoutsOf(source).Zip(LayoutsOf(copy)))
        {
            Assert.AreNotSame(a, b);
            Assert.AreNotSame(Box(a), Box(b));
        }

        Box(copy.StanzaLayout).Text = "changed";
        Assert.AreEqual("stanza", Box(source.StanzaLayout).Text);
    });

    [TestMethod]
    public Task CopyFrom_KeepsTheTargetsLayoutObject_AndDropsLayoutsTheSourceLacks() => Run(() =>
    {
        var source = new BaseSlideTheme { StanzaLayout = Layout("new") };
        var target = new BaseSlideTheme { StanzaLayout = Layout("old"), SlideLayout = Layout("gone") };
        var kept = target.StanzaLayout;

        target.CopyFrom(source);

        Assert.AreSame(kept, target.StanzaLayout);
        Assert.AreEqual("new", Box(kept).Text);
        Assert.AreEqual(2, kept!.SlideElements.Count);
        Assert.AreNotSame(Box(source.StanzaLayout), Box(kept));
        Assert.IsNull(target.SlideLayout);

        target.CopyFrom(target);
        Assert.AreEqual("new", Box(target.StanzaLayout).Text);
        Assert.AreEqual(2, target.StanzaLayout!.SlideElements.Count);
    });

    /// <summary>"Layouts" notifications and theme.Changed emissions caused by <paramref name="edit"/>.</summary>
    private static void AssertNotifies(BaseSlideTheme theme, Action edit, bool expected, string what)
    {
        Dispatcher.UIThread.RunJobs();
        int layouts = 0, changed = 0, any = 0;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, e) =>
        {
            if (e.PropertyName == BaseSlideTheme.LayoutsPropertyName) layouts++;
        };
        theme.PropertyChanged += handler;
        using var a = theme.Changed.Subscribe(_ => changed++);
        // what ScriptureItemInstance (repaginate) and the slide instances (re-render) listen with
        using var b = theme.WhenAnyPropertyChanged().Subscribe(_ => any++);

        edit();
        Dispatcher.UIThread.RunJobs();
        theme.PropertyChanged -= handler;

        Assert.AreEqual(expected, layouts > 0, what + ": Layouts");
        Assert.AreEqual(expected, changed > 0, what + ": Changed");
        Assert.AreEqual(expected, any > 0, what + ": WhenAnyPropertyChanged");
    }

    [TestMethod]
    public Task EditingALayout_NotifiesTheTheme() => Run(() =>
    {
        var theme = new BaseSlideTheme();
        AssertNotifies(theme, () => theme.StanzaLayout = Layout("a"), true, "attach");
        var layout = theme.StanzaLayout!;

        AssertNotifies(theme, () => Box(layout).Text = "b", true, "text");
        AssertNotifies(theme, () => Box(layout).X = 99, true, "move");
        AssertNotifies(theme, () => Box(layout).LineHeightEm = 1.5M, true, "line height");
        AssertNotifies(theme, () => Box(layout).FontFamilyAsText = "Verdana", true, "font");
        AssertNotifies(theme, () => layout.BackgroundArgb = ArgbColor.White, true, "background colour");
        AssertNotifies(theme, () => layout.BackgroundOpacity = 10, true, "background opacity");

        var added = new ImageElement();
        AssertNotifies(theme, () => layout.SlideElements.Add(added), true, "add element");
        AssertNotifies(theme, () => added.Width = 5, true, "edit added element");
        AssertNotifies(theme, () => layout.SlideElements.Remove(added), true, "remove element");
        AssertNotifies(theme, () => added.Width = 6, false, "edit removed element");

        var replaced = layout.SlideElements;
        AssertNotifies(theme,
            () => layout.SlideElements = new System.Collections.ObjectModel.ObservableCollection<SlideElement> { added },
            true, "replace elements");
        AssertNotifies(theme, () => added.Width = 7, true, "edit element of the new collection");
        AssertNotifies(theme, () => replaced.Add(new ImageElement()), false, "edit the old collection");

        AssertNotifies(theme, () => theme.StanzaLayout = null, true, "detach");
        AssertNotifies(theme, () => layout.BackgroundOpacity = 20, false, "edit detached layout");
        AssertNotifies(theme, () => added.Width = 8, false, "edit detached element");
    });

    [TestMethod]
    public Task ALoadedThemesLayouts_AreWatched() => Run(() =>
    {
        var fromXml = FromXml(Xml(ThemeWithAllLayouts()));
        AssertNotifies(fromXml, () => Box(fromXml.FirstSlideLayout).Text = "x", true, "XML");

        var fromJson = JsonConvert.DeserializeObject<BaseSlideTheme>(JsonConvert.SerializeObject(fromXml))!;
        AssertNotifies(fromJson, () => Box(fromJson.FollowingSlidesLayout).Text = "y", true, "JSON");

        var copy = new BaseSlideTheme();
        copy.CopyFrom(fromJson);
        AssertNotifies(copy, () => Box(copy.SlideLayout).Text = "z", true, "copy");
    });
}
