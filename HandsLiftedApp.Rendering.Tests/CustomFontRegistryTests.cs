using System;
using System.IO;
using System.Linq;
using HandsLiftedApp.Rendering;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace HandsLiftedApp.Rendering.Tests;

[TestClass]
public class CustomFontRegistryTests
{
    private string _dir = null!;

    [TestInitialize]
    public void Setup() => _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "fonts-" + Guid.NewGuid())).FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    // The tests copy an installed font file into a folder that stands in for <media library>\Fonts.
    private string CopyFont(string fileName, string? subfolder = null)
    {
        var source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), fileName);
        if (!File.Exists(source)) Assert.Inconclusive($"{fileName} is not installed on this machine");
        var dir = subfolder == null ? _dir : Directory.CreateDirectory(Path.Combine(_dir, subfolder)).FullName;
        var dest = Path.Combine(dir, fileName);
        File.Copy(source, dest);
        return dest;
    }

    [TestMethod]
    public void Load_ReadsFamilyAndWeightFromTheFontFile_IncludingSubfolders()
    {
        CopyFont("arial.ttf", "Arial family");
        CopyFont("arialbd.ttf", "Arial family");
        File.WriteAllText(Path.Combine(_dir, "notes.txt"), "not a font");
        File.WriteAllText(Path.Combine(_dir, "broken.ttf"), "not a font either");

        var registry = new CustomFontRegistry();
        registry.Load(_dir);

        CollectionAssert.AreEqual(new[] { "Arial" }, registry.Families.ToArray());
        CollectionAssert.AreEqual(new[] { 400, 700 }, registry.WeightsOf("arial").ToArray());
    }

    [TestMethod]
    public void Open_ReturnsAFreshTypefaceEachCall_OfTheNearestWeight()
    {
        CopyFont("arial.ttf");
        CopyFont("arialbd.ttf");
        var registry = new CustomFontRegistry();
        registry.Load(_dir);

        using var regular = registry.Open("Arial", 400, false)!;
        using var bold = registry.Open("Arial", 800, false)!;
        using var again = registry.Open("Arial", 400, false)!;

        Assert.AreEqual(400, regular.FontWeight);
        Assert.AreEqual(700, bold.FontWeight, "nearest available weight");
        Assert.AreNotSame(regular, again, "every call hands the caller its own typeface");
    }

    [TestMethod]
    public void OpenedTypeface_StillWorksAfterTheFileIsDeleted_AndTheFileIsNotLocked()
    {
        var path = CopyFont("arial.ttf");
        var registry = new CustomFontRegistry();
        registry.Load(_dir);

        using var typeface = registry.Open("Arial", 400, false)!;
        File.Delete(path); // would throw if the registry held the file open

        using var font = new SKFont(typeface, 20);
        Assert.IsTrue(font.MeasureText("Hello") > 0);
    }

    [TestMethod]
    public void MissingOrNullFolder_LoadsNothing_AndReloadReplacesTheFonts()
    {
        CopyFont("arial.ttf");
        var registry = new CustomFontRegistry();
        registry.Load(_dir);
        Assert.AreEqual(1, registry.Families.Count);

        var changes = 0;
        registry.Changed += (_, _) => changes++;
        registry.Load(null);

        Assert.AreEqual(0, registry.Families.Count);
        Assert.IsNull(registry.Open("Arial", 400, false));
        Assert.IsFalse(registry.HasFamily("Arial"));
        Assert.AreEqual(1, changes);

        registry.Load(Path.Combine(_dir, "does-not-exist"));
        Assert.AreEqual(0, registry.Families.Count);
    }

    [TestMethod]
    public void CompositeProvider_PrefersCustomFont_ElseFallsBack()
    {
        CopyFont("arial.ttf");
        var registry = new CustomFontRegistry();
        registry.Load(_dir);
        var fallback = new CountingProvider();
        var provider = new CompositeFontProvider(registry, fallback);

        using var custom = provider.Get("Arial", 400, false);
        Assert.AreEqual(0, fallback.Calls);

        var other = provider.Get("Some Other Family", 400, false);
        Assert.AreEqual(1, fallback.Calls);
    }

    private sealed class CountingProvider : IFontProvider
    {
        public int Calls { get; private set; }

        public SKTypeface Get(string family, int weight, bool italic)
        {
            Calls++;
            return SKTypeface.Default;
        }
    }
}
