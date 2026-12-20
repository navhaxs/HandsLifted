using HandsLiftedApp.Core.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Services;

[TestClass]
public class StartupIssuesTests
{
    [TestInitialize]
    public void Init() => StartupIssues.Reset();

    [TestCleanup]
    public void Cleanup() => StartupIssues.Reset();

    [TestMethod]
    public void Report_IgnoresDuplicateKey()
    {
        Assert.IsTrue(StartupIssues.Report("ndi", "NDI", "a"));
        Assert.IsFalse(StartupIssues.Report("ndi", "NDI", "b"));
        Assert.AreEqual(1, StartupIssues.TakeUnshown().Count);
    }

    [TestMethod]
    public void TakeUnshown_ReturnsEachIssueOnce()
    {
        StartupIssues.Report("a", "A", "x");
        Assert.AreEqual(1, StartupIssues.TakeUnshown().Count);
        Assert.AreEqual(0, StartupIssues.TakeUnshown().Count);
        StartupIssues.Report("b", "B", "y");
        CollectionAssert.AreEqual(new[] { "b" }, StartupIssues.TakeUnshown().Select(i => i.Key).ToArray());
    }

    [TestMethod]
    public void Report_RaisesEventOnlyForNewIssues()
    {
        var seen = new List<string>();
        void Handler(StartupIssue i) => seen.Add(i.Key);
        StartupIssues.Reported += Handler;
        try
        {
            StartupIssues.Report("a", "A", "x");
            StartupIssues.Report("a", "A", "x");
        }
        finally { StartupIssues.Reported -= Handler; }
        CollectionAssert.AreEqual(new[] { "a" }, seen);
    }

    [TestMethod]
    public void BuildWarning_NullWhenEmpty_OwnTextWhenOne_ListWhenSeveral()
    {
        Assert.IsNull(StartupIssues.BuildWarning(Array.Empty<StartupIssue>()));

        var one = StartupIssues.BuildWarning(new[] { new StartupIssue("a", "Title A", "Body A") });
        Assert.AreEqual("Title A", one!.Title);
        Assert.AreEqual("Body A", one.Message);

        var many = StartupIssues.BuildWarning(new[]
        {
            new StartupIssue("a", "Title A", "Body A"),
            new StartupIssue("b", "Title B", "Body B"),
        });
        StringAssert.Contains(many!.Message, "Title A");
        StringAssert.Contains(many.Message, "Body B");
    }
}
