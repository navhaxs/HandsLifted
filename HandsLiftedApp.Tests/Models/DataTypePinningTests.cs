using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Xml.Serialization;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;

namespace HandsLiftedApp.Tests.Models;

/// <summary>
/// Pins the on-disk text of colours, font families, font weights, alignments and styles (XML playlists/themes and the
/// JSON app state). HandsLiftedApp.Data stopped using Avalonia's types for these; saved files must keep loading and
/// keep being written exactly as before. Strings only, so the tests do not depend on which type holds the value.
/// </summary>
[TestClass]
public class DataTypePinningTests
{
    private static string ToXml<T>(T value)
    {
        using var sw = new StringWriter();
        new XmlSerializer(typeof(T)).Serialize(sw, value);
        return sw.ToString();
    }

    private static T FromXml<T>(string xml)
    {
        using var sr = new StringReader(xml);
        return (T)new XmlSerializer(typeof(T)).Deserialize(sr)!;
    }

    private static string Child(string xml, string name) =>
        XDocument.Parse(xml).Root!.Elements().Single(e => e.Name.LocalName == name).Value;

    // ---- colours ----

    [DataTestMethod]
    [DataRow("White", "White")]
    [DataRow("Black", "Black")]
    [DataRow("#ff4d347f", "#ff4d347f")]
    [DataRow("#4d347f", "#ff4d347f")]
    [DataRow("#80ff0000", "#80ff0000")]
    [DataRow("#fff", "White")]
    [DataRow("#00000000", "#00000000")]
    [DataRow("Cyan", "Aqua")]       // Avalonia prints the first name for a shared value
    [DataRow("Magenta", "Fuchsia")]
    [DataRow("Transparent", "Transparent")]
    [DataRow("CornflowerBlue", "CornflowerBlue")]
    public void XmlColor_WritesAndReadsTheSameText(string input, string written)
    {
        var theme = new BaseSlideTheme { TextColour = input };

        var xml = ToXml(theme);
        Assert.AreEqual(written, Child(xml, "TextColour"));

        var back = FromXml<BaseSlideTheme>(xml);
        Assert.AreEqual(written, Child(ToXml(back), "TextColour"));
    }

    [TestMethod]
    public void XmlColor_UnparseableTextBecomesTransparent()
    {
        var xml = ToXml(new BaseSlideTheme()).Replace("<TextColour>White</TextColour>", "<TextColour>not a colour</TextColour>");

        var back = FromXml<BaseSlideTheme>(xml);

        // Colors.Transparent in Avalonia is #00FFFFFF, not default(Color)
        Assert.AreEqual("Transparent", Child(ToXml(back), "TextColour"));
    }

    [TestMethod]
    public void XmlColor_JsonIsTheColourString()
    {
        XmlColor c = "#80ff0000";
        Assert.AreEqual("\"#80ff0000\"", JsonConvert.SerializeObject(c));
        Assert.AreEqual("\"#80ff0000\"", JsonConvert.SerializeObject(JsonConvert.DeserializeObject<XmlColor>("\"#80ff0000\"")));
        // Old appstate.json files wrote "{}": must load as transparent.
        Assert.AreEqual("\"Transparent\"", JsonConvert.SerializeObject(JsonConvert.DeserializeObject<XmlColor>("{}")));
    }

    // ---- theme defaults and a full round trip ----

    [TestMethod]
    public void Theme_DefaultsAreWrittenAsBefore()
    {
        var xml = ToXml(new BaseSlideTheme());

        Assert.AreEqual("Arial", Child(xml, "FontFamily"));
        Assert.AreEqual("Normal", Child(xml, "FontWeight"));
        Assert.AreEqual("Normal", Child(xml, "FontStyle"));
        Assert.AreEqual("White", Child(xml, "TextColour"));
        Assert.AreEqual("Black", Child(xml, "BackgroundColour"));
        Assert.AreEqual("Black", Child(xml, "DropShadowColour"));
        Assert.AreEqual("Center", Child(xml, "TextAlignment"));
        Assert.AreEqual("Center", Child(xml, "TitleTextAlignment"));
        Assert.AreEqual("Center", Child(xml, "CopyrightTextAlignment"));
        Assert.AreEqual("Center", Child(xml, "TitleVerticalAlignment"));
    }

    private const string VariedTheme = @"<?xml version=""1.0"" encoding=""utf-16""?>
<BaseSlideTheme>
  <FontFamily>Garamond</FontFamily>
  <FontWeight>SemiBold</FontWeight>
  <FontStyle>Oblique</FontStyle>
  <TextColour>#80ff0000</TextColour>
  <TextAlignment>Justify</TextAlignment>
  <TitleTextAlignment>Start</TitleTextAlignment>
  <CopyrightTextAlignment>Right</CopyrightTextAlignment>
  <TitleVerticalAlignment>Bottom</TitleVerticalAlignment>
  <BackgroundColour>#4d347f</BackgroundColour>
  <DropShadowColour>Red</DropShadowColour>
</BaseSlideTheme>";

    [TestMethod]
    public void Theme_VariedValuesRoundTripAsText()
    {
        var theme = FromXml<BaseSlideTheme>(VariedTheme);
        var xml = ToXml(theme);

        Assert.AreEqual("Garamond", Child(xml, "FontFamily"));
        Assert.AreEqual("DemiBold", Child(xml, "FontWeight")); // 600 has two names; the first declared is written
        Assert.AreEqual("Oblique", Child(xml, "FontStyle"));
        Assert.AreEqual("#80ff0000", Child(xml, "TextColour"));
        Assert.AreEqual("Justify", Child(xml, "TextAlignment"));
        Assert.AreEqual("Start", Child(xml, "TitleTextAlignment"));
        Assert.AreEqual("Right", Child(xml, "CopyrightTextAlignment"));
        Assert.AreEqual("Bottom", Child(xml, "TitleVerticalAlignment"));
        Assert.AreEqual("#ff4d347f", Child(xml, "BackgroundColour"));
        Assert.AreEqual("Red", Child(xml, "DropShadowColour"));
        Assert.AreEqual(600, (int)theme.FontWeight);
    }

    [DataTestMethod]
    [DataRow("Thin", 100)]
    [DataRow("ExtraLight", 200)]
    [DataRow("UltraLight", 200)]
    [DataRow("Light", 300)]
    [DataRow("SemiLight", 350)]
    [DataRow("Normal", 400)]
    [DataRow("Regular", 400)]
    [DataRow("Medium", 500)]
    [DataRow("DemiBold", 600)]
    [DataRow("SemiBold", 600)]
    [DataRow("Bold", 700)]
    [DataRow("ExtraBold", 800)]
    [DataRow("Black", 900)]
    [DataRow("Heavy", 900)]
    [DataRow("ExtraBlack", 950)]
    [DataRow("700", 700)]
    [DataRow("450", 450)]
    public void FontWeight_ReadsNamesAndNumbers(string text, int expected)
    {
        // minimal XML: a full ToXml also holds CalculatedTextFontBold, whose setter resets the weight when read
        var xml = VariedTheme.Replace("<FontWeight>SemiBold</FontWeight>", $"<FontWeight>{text}</FontWeight>");

        Assert.AreEqual(expected, (int)FromXml<BaseSlideTheme>(xml).FontWeight);
    }

    [DataTestMethod]
    [DataRow(100, "Thin")]
    [DataRow(200, "ExtraLight")]
    [DataRow(300, "Light")]
    [DataRow(350, "SemiLight")]
    [DataRow(400, "Normal")]
    [DataRow(500, "Medium")]
    [DataRow(600, "DemiBold")]
    [DataRow(700, "Bold")]
    [DataRow(800, "ExtraBold")]
    [DataRow(900, "Black")]
    [DataRow(950, "ExtraBlack")]
    [DataRow(450, "450")]
    public void FontWeight_WrittenName(int weight, string name)
    {
        var theme = new BaseSlideTheme { FontWeight = weight };

        Assert.AreEqual(name, Child(ToXml(theme), "FontWeight"));
    }

    [TestMethod]
    public void FontWeight_JsonIsTheNumber()
    {
        XmlFontWeight w = 700;
        Assert.AreEqual("700", JsonConvert.SerializeObject(w));
        Assert.AreEqual(600, (int)JsonConvert.DeserializeObject<XmlFontWeight>("\"SemiBold\"")!);
        Assert.AreEqual(400, (int)JsonConvert.DeserializeObject<XmlFontWeight>("{}")!);
    }

    [TestMethod]
    public void FontFamily_SingleAndListAreWrittenAsBefore()
    {
        var single = new BaseSlideTheme { FontFamily = "Garamond" };
        Assert.AreEqual("Garamond", Child(ToXml(single), "FontFamily"));
        Assert.AreEqual("Garamond", single.FontFamilyAsText);

        var list = new BaseSlideTheme { FontFamily = "Garamond, Playfair Display" };
        Assert.AreEqual("compositefont:Garamond, Playfair Display#Garamond, Playfair Display", Child(ToXml(list), "FontFamily"));
    }

    [TestMethod]
    public void FontFamily_JsonIsTheString()
    {
        XmlFontFamily f = "Garamond";
        Assert.AreEqual("\"Garamond\"", JsonConvert.SerializeObject(f));
        Assert.AreEqual("Garamond", (string)JsonConvert.DeserializeObject<XmlFontFamily>("\"Garamond\"")!);
        Assert.AreEqual("Arial", (string)JsonConvert.DeserializeObject<XmlFontFamily>("{}")!);
    }

    // ---- enums: Newtonsoft writes them as numbers by default ----

    [TestMethod]
    public void ThemeJson_EnumsAreNumbers()
    {
        var theme = FromXml<BaseSlideTheme>(VariedTheme);
        var json = Newtonsoft.Json.Linq.JObject.Parse(JsonConvert.SerializeObject(theme));

        Assert.AreEqual(6, (int)json["TextAlignment"]!);          // Justify
        Assert.AreEqual(3, (int)json["TitleTextAlignment"]!);     // Start
        Assert.AreEqual(2, (int)json["CopyrightTextAlignment"]!); // Right
        Assert.AreEqual(3, (int)json["TitleVerticalAlignment"]!); // Bottom
        Assert.AreEqual(2, (int)json["FontStyle"]!);              // Oblique
    }

    // ---- other Data models that carried colours / alignments ----

    [TestMethod]
    public void TextElement_RoundTripsAsText()
    {
        var xml = @"<?xml version=""1.0"" encoding=""utf-16""?>
<TextElement xmlns=""" + HandsLiftedApp.Data.Constants.Namespace + @""">
  <FontFamily>Garamond</FontFamily>
  <FontWeight>Bold</FontWeight>
  <TextAlignment>Right</TextAlignment>
  <VerticalAlignment>Top</VerticalAlignment>
  <ForegroundColour>#80ff0000</ForegroundColour>
  <BackgroundColour>#4d347f</BackgroundColour>
</TextElement>";
        var el = FromXml<TextElement>(xml);
        var back = ToXml(el);

        Assert.AreEqual("Garamond", Child(back, "FontFamily"));
        Assert.AreEqual("Bold", Child(back, "FontWeight"));
        Assert.AreEqual("Right", Child(back, "TextAlignment"));
        Assert.AreEqual("Top", Child(back, "VerticalAlignment"));
        Assert.AreEqual("#80ff0000", Child(back, "ForegroundColour"));
        Assert.AreEqual("#ff4d347f", Child(back, "BackgroundColour"));
        Assert.IsTrue(el.IsBold);
        Assert.AreEqual("Garamond", el.FontFamilyAsText);
    }

    [TestMethod]
    public void TextElement_Defaults()
    {
        var back = ToXml(new TextElement());

        Assert.AreEqual("Arial", Child(back, "FontFamily"));
        Assert.AreEqual("Normal", Child(back, "FontWeight"));
        Assert.AreEqual("Center", Child(back, "TextAlignment"));
        Assert.AreEqual("Center", Child(back, "VerticalAlignment"));
        Assert.AreEqual("White", Child(back, "ForegroundColour"));
        Assert.AreEqual("#ff4d347f", Child(back, "BackgroundColour"));
    }

    [TestMethod]
    public void CustomSlide_BackgroundColourDefault()
    {
        Assert.AreEqual("#ff4d347f", Child(ToXml(new CustomSlide()), "BackgroundColour"));
    }

    [TestMethod]
    public void SectionHeading_GroupColourDefault_AndNoDerivedElement()
    {
        var xml = ToXml(new SectionHeadingItem());

        Assert.AreEqual("#ff4d347f", Child(xml, "GroupColour"));
        Assert.IsFalse(xml.Contains("ItemGroup"), "the derived binding view must not be serialised");
    }

    [TestMethod]
    public void SongStanza_DefaultColoursByName()
    {
        // Name-prefix defaults, stepped down per number: these go through the colour darken maths.
        string Colour(string name) => new SongStanza(Guid.NewGuid(), name, "x").Colour;

        Assert.AreEqual("#d5c317", Colour("Intro"));
        Assert.AreEqual("#9a93cd", Colour("Tag"));
        Assert.AreEqual("#ffded9fa", Colour("Chorus"));
        Assert.AreEqual("#ffd9ecff", Colour("Verse"));
        Assert.AreEqual("#ffd9ecff", Colour("Verse 1"));
        Assert.AreEqual("#fff7d7e3", Colour("Bridge"));
    }

    [TestMethod]
    public void SongStanza_SteppedDownColours()
    {
        string Colour(string name) => new SongStanza(Guid.NewGuid(), name, "x").Colour;

        // pinned from the Avalonia-based implementation
        Assert.AreEqual(PinnedVerse2 + "," + PinnedVerse4 + "," + PinnedChorus3,
            Colour("Verse 2") + "," + Colour("Verse 4") + "," + Colour("Chorus 3"));
    }

    // Filled in from the pre-refactor implementation (see the run that created this file).
    private const string PinnedVerse2 = "#ffc6e3ff";
    private const string PinnedVerse4 = "#ffa3d1ff";
    private const string PinnedChorus3 = "#ffc2b8f6";
}
