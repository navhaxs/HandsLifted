using System;
using System.Linq;
using System.Reflection;
using Avalonia.Media;
using HandsLiftedApp.Controls.Extensions;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.SlideTheme;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using AvaloniaVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace HandsLiftedApp.Tests.Models;

/// <summary>
/// HandsLiftedApp.Data has its own colour/enum types instead of Avalonia's. These tests keep them in step with Avalonia's
/// (the one place both are visible), so a conversion in Core is always a faithful one and the saved text never changes.
/// </summary>
[TestClass]
public class DataTypeParityTests
{
    private static void AssertSameEnum<TData, TAvalonia>() where TData : struct, Enum where TAvalonia : struct, Enum
    {
        var data = Enum.GetNames<TData>().Select(n => (n, Convert.ToInt32(Enum.Parse<TData>(n)))).ToList();
        var avalonia = Enum.GetNames<TAvalonia>().Select(n => (n, Convert.ToInt32(Enum.Parse<TAvalonia>(n)))).ToList();

        CollectionAssert.AreEqual(avalonia, data, $"{typeof(TData).Name} must mirror {typeof(TAvalonia).Name} member for member");
    }

    [TestMethod] public void FontWeight_MirrorsAvalonia() => AssertSameEnum<SlideFontWeight, FontWeight>();
    [TestMethod] public void FontStyle_MirrorsAvalonia() => AssertSameEnum<SlideFontStyle, FontStyle>();
    [TestMethod] public void TextAlignment_MirrorsAvalonia() => AssertSameEnum<SlideTextAlignment, TextAlignment>();
    [TestMethod] public void VerticalAlignment_MirrorsAvalonia() => AssertSameEnum<SlideVerticalAlignment, AvaloniaVerticalAlignment>();

    [TestMethod]
    public void EnumConversions_RoundTrip()
    {
        foreach (var v in Enum.GetValues<FontWeight>()) Assert.AreEqual(v, v.ToData().ToAvalonia());
        foreach (var v in Enum.GetValues<FontStyle>()) Assert.AreEqual(v, v.ToData().ToAvalonia());
        foreach (var v in Enum.GetValues<TextAlignment>()) Assert.AreEqual(v, v.ToData().ToAvalonia());
        foreach (var v in Enum.GetValues<AvaloniaVerticalAlignment>()) Assert.AreEqual(v, v.ToData().ToAvalonia());
    }

    [TestMethod]
    public void EveryNamedColour_ParsesAndPrintsLikeAvalonia()
    {
        var names = typeof(Colors).GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(Color)).Select(p => p.Name).ToList();
        Assert.IsTrue(names.Count > 100);

        foreach (var name in names)
        {
            var expected = Color.Parse(name);
            var actual = ArgbColor.Parse(name);

            Assert.AreEqual(expected, actual.ToAvalonia(), name);
            Assert.AreEqual(expected.ToString(), actual.ToString(), name);
            Assert.AreEqual(expected.ToString(), ArgbColor.Parse(expected.ToString()).ToString(), name);
        }
    }

    [DataTestMethod]
    [DataRow("#fff")]
    [DataRow("#8f00")]
    [DataRow("#4d347f")]
    [DataRow("#804d347f")]
    [DataRow("#FF00FF")]
    [DataRow("white")]
    [DataRow("CornflowerBlue")]
    public void ColourText_ParsesAndPrintsLikeAvalonia(string text)
    {
        var expected = Color.Parse(text);
        var actual = ArgbColor.Parse(text);

        Assert.AreEqual(expected, actual.ToAvalonia());
        Assert.AreEqual(expected.ToString(), actual.ToString());
    }

    [DataTestMethod]
    [DataRow("")]
    [DataRow("#12")]
    [DataRow("#12345")]
    [DataRow("#gg0000")]
    [DataRow("notacolour")]
    public void BadColourText_IsRejectedLikeAvalonia(string text)
    {
        Assert.IsFalse(Color.TryParse(text, out _));
        Assert.IsFalse(ArgbColor.TryParse(text, out _));
    }

    [TestMethod]
    public void AllRgbaRoundTripsThroughText()
    {
        var rng = new Random(7);
        for (var i = 0; i < 2000; i++)
        {
            var c = Color.FromArgb((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256));
            var a = c.ToArgb();

            Assert.AreEqual(c.ToString(), a.ToString());
            Assert.AreEqual(a, ArgbColor.Parse(a.ToString()));
        }
    }

    [TestMethod]
    public void Default_IsNotTransparent()
    {
        // default(Color) is #00000000, Colors.Transparent is #00FFFFFF: the models rely on the difference
        Assert.AreEqual(default(Color).ToString(), default(ArgbColor).ToString());
        Assert.AreEqual(Colors.Transparent.ToString(), ArgbColor.Transparent.ToString());
        Assert.AreNotEqual(default(ArgbColor), ArgbColor.Transparent);
    }

    [TestMethod]
    public void FontFamily_RoundTripsThroughAvalonia()
    {
        foreach (var text in new[] { "Arial", "Garamond, Playfair Display" })
        {
            XmlFontFamily f = text;

            Assert.AreEqual(FontFamily.Parse(text).ToString(), (string)f, text);
            Assert.AreEqual(FontFamily.Parse(text).ToString(), f.ToAvalonia().ToString(), text);
        }
    }

    [TestMethod]
    public void CompositeFontFamily_IsNotWrappedAgainOnReload()
    {
        // The Avalonia-based version re-wrapped a composite family on every load; the text must now be stable.
        XmlFontFamily once = "Garamond, Playfair Display";
        XmlFontFamily twice = (string)once;
        XmlFontFamily thrice = (string)twice;

        Assert.AreEqual((string)once, (string)twice);
        Assert.AreEqual((string)once, (string)thrice);
    }

    [TestMethod]
    public void DataProject_HasNoAvaloniaReference()
    {
        var data = typeof(BaseSlideTheme).Assembly;
        var offenders = data.GetReferencedAssemblies()
            .Select(a => a.Name ?? "")
            .Where(n => n.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase)
                        || n.StartsWith("HandsLiftedApp.XTransitioning", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.AreEqual(0, offenders.Count,
            "HandsLiftedApp.Data must stay UI-free (it is shared with the browser build). Referenced: " + string.Join(", ", offenders));
    }
}
