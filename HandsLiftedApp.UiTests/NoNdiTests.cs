using System.Diagnostics;
using HandsLiftedApp.Core;
using HandsLiftedApp.UiTests.Support;

namespace HandsLiftedApp.UiTests;

[TestClass]
public class NoNdiTests
{
    /// <summary>
    /// Opening the main window also creates the projector window and its NDI senders. The native NDI library listens
    /// on every network interface as soon as a sender exists, so each checkout's testhost.exe raises its own Windows
    /// Firewall prompt. Tests must never load it.
    /// </summary>
    [TestMethod]
    public Task OpeningTheMainWindow_DoesNotLoadNdi() => HeadlessSession.Run(() =>
    {
        var window = UiTestHelpers.OpenMainWindow();
        if (OperatingSystem.IsWindows())
            Assert.IsNotNull(Globals.Instance.MainViewModel.ProjectorWindow, "the path that creates the senders");

        var loaded = Process.GetCurrentProcess().Modules.Cast<ProcessModule>()
            .Select(m => m.ModuleName)
            .Where(n => n.StartsWith("Processing.NDI", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.AreEqual(0, loaded.Count, string.Join(", ", loaded));
        window.Close();
    });
}
