using System;
using System.IO;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Rendering;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Services;

[TestClass]
public class CustomFontServiceTests
{
    private string _library = null!;
    private AppPreferencesViewModel? _savedPrefs;

    [TestInitialize]
    public void Setup()
    {
        _library = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "fontlib-" + Guid.NewGuid())).FullName;
        _savedPrefs = Globals.Instance.AppPreferences;
        Globals.Instance.AppPreferences = new AppPreferencesViewModel { MediaLibraryPath = _library };
    }

    [TestCleanup]
    public void Cleanup()
    {
        CustomFontService.Stop();
        Globals.Instance.AppPreferences = _savedPrefs!;
        try { Directory.Delete(_library, true); } catch (IOException) { }
    }

    [TestMethod]
    public void FolderFor_IsTheFontsFolderOfTheLibrary_OrNullWithoutOne()
    {
        Assert.AreEqual(Path.Combine(_library, "Fonts"), CustomFontService.FolderFor(_library));
        Assert.IsNull(CustomFontService.FolderFor(null));
        Assert.IsNull(CustomFontService.FolderFor("  "));
    }

    [TestMethod]
    public void Refresh_CreatesTheFolder_AndPicksUpFilesAddedSince()
    {
        var fonts = Path.Combine(_library, "Fonts");
        var summary = CustomFontService.Refresh();

        Assert.IsTrue(Directory.Exists(fonts), "the folder is created so users can see where fonts go");
        StringAssert.StartsWith(summary, "0 font families");

        var arial = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
        if (!File.Exists(arial)) Assert.Inconclusive("arial.ttf is not installed on this machine");
        File.Copy(arial, Path.Combine(fonts, "arial.ttf"));
        File.WriteAllText(Path.Combine(fonts, "broken.ttf"), "not a font");

        summary = CustomFontService.Refresh();

        StringAssert.StartsWith(summary, "1 font families");
        StringAssert.Contains(summary, "1 file(s) skipped");
        Assert.IsTrue(RenderServices.CustomFonts.HasFamily("Arial"));
    }

    [TestMethod]
    public void Describe_WithoutALibrary_SaysSo()
    {
        StringAssert.Contains(CustomFontService.Describe(null), "No media library");
        StringAssert.Contains(CustomFontService.Describe(Path.Combine(_library, "nope")), "not found");
    }
}
