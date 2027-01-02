using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Importer.OnlineSongLyrics;

namespace HandsLiftedApp.Tests;

/// <summary>
/// A profile redirected with HANDSLIFTED_DATA_DIR (tests, tools\devtools.ps1) must not point at anything outside
/// itself; a normal install keeps its usual locations.
/// </summary>
[TestClass]
public class ProfileIsolationTests
{
    private static readonly string Profile = Path.Combine(Path.GetTempPath(), "ProfileIsolationTests");

    private static void AssertInProfile(string? path) =>
        StringAssert.StartsWith(path, Profile + Path.DirectorySeparatorChar);

    [TestMethod]
    public void DefaultLibraries_OfARedirectedProfile_AreInsideIt()
    {
        var libraries = LibraryViewModel.DefaultLibraries(Profile);

        Assert.AreEqual(4, libraries.Count);
        foreach (var library in libraries) AssertInProfile(library.Directory);
    }

    [TestMethod]
    public void DefaultLibraries_OfANormalInstall_AreUnchanged()
    {
        var libraries = LibraryViewModel.DefaultLibraries(null);

        CollectionAssert.AreEqual(new[] { "Songs", "Church News", "Sermon Media", "Kids Talks" },
            libraries.Select(l => l.Label).ToList());
        Assert.AreEqual(@"D:\data\VisionScreens\Song Library", libraries[0].Directory);
        StringAssert.StartsWith(libraries[1].Directory, @"H:\");
    }

    [TestMethod]
    public void NewPreferences_OfARedirectedProfile_PointInsideIt()
    {
        var preferences = AppPreferencesViewModel.CreateNew(Profile);

        AssertInProfile(preferences.MediaLibraryPath);
        AssertInProfile(preferences.LibraryPath);
    }

    [TestMethod]
    public void NewPreferences_OfANormalInstall_AreUnchanged()
    {
        var preferences = AppPreferencesViewModel.CreateNew(null);

        Assert.IsNull(preferences.MediaLibraryPath);
        Assert.AreEqual(@"C:\VisionScreens\TestSongs\", preferences.LibraryPath);
    }

    [TestMethod]
    public void ImportCacheAndBrowserProfile_FollowARedirectedProfile()
    {
        AssertInProfile(ImportCacheService.CacheRootFor(Profile));
        AssertInProfile(ImporterBrowserProfile.UserDataFolderFor(Profile));
    }

    [TestMethod]
    public void ImportCacheAndBrowserProfile_OfANormalInstall_AreUnchanged()
    {
        Assert.AreEqual(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "VisionScreens", "ImportCache"), ImportCacheService.CacheRootFor(null));
        Assert.AreEqual(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "HandsLifted", "WebView2"), ImporterBrowserProfile.UserDataFolderFor(null));
    }
}
