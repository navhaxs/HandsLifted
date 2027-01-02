using System.IO;
using System.Xml.Linq;
using HandsLiftedApp.Core.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Services
{
    [TestClass]
    public class PlaylistTemplateServiceTests
    {
        private string _dir = null!;
        private string _source = null!;

        private const string SourceXml =
            "<?xml version=\"1.0\"?><Playlist><Title>Sunday</Title><Items><Logo /></Items></Playlist>";

        [TestInitialize]
        public void Setup()
        {
            _dir = Directory.CreateTempSubdirectory("playlist-template-").FullName;
            _source = Path.Combine(_dir, "Sunday.xml");
            File.WriteAllText(_source, SourceXml);
        }

        [TestCleanup]
        public void Cleanup() => Directory.Delete(_dir, true);

        [TestMethod]
        public void Create_WritesCopyNamedAfterTitle_WithThatTitle()
        {
            var path = PlaylistTemplateService.Create(_source, "  Easter Service ");

            Assert.AreEqual(Path.Combine(_dir, "Easter Service.xml"), path);
            var root = XDocument.Load(path).Root!;
            Assert.AreEqual("Easter Service", root.Element("Title")!.Value);
            Assert.AreEqual(1, root.Element("Items")!.Elements().Count());
            Assert.AreEqual(SourceXml, File.ReadAllText(_source));
        }

        [TestMethod]
        public void Validate_RejectsExistingFile()
        {
            Assert.IsNotNull(PlaylistTemplateService.Validate(_source, "sunday"));
            Assert.ThrowsException<IOException>(() => PlaylistTemplateService.Create(_source, "Sunday"));
            Assert.AreEqual(SourceXml, File.ReadAllText(_source));
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("   ")]
        [DataRow("a/b")]
        [DataRow("..\\up")]
        [DataRow("what?")]
        [DataRow("trailing.")]
        public void Validate_RejectsNamesThatCannotBeAFileName(string title)
        {
            Assert.IsNotNull(PlaylistTemplateService.Validate(_source, title));
        }

        [TestMethod]
        public void Validate_RejectsMissingSource()
        {
            Assert.IsNotNull(PlaylistTemplateService.Validate(Path.Combine(_dir, "gone.xml"), "New"));
        }

        [TestMethod]
        public void Validate_AcceptsFreshTitle()
        {
            Assert.IsNull(PlaylistTemplateService.Validate(_source, "Youth Night"));
        }
    }
}
