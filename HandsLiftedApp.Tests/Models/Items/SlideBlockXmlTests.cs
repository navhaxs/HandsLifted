using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Xml.Serialization;
using HandsLiftedApp.Core;
using HandsLiftedApp.Data.Models;
using HandsLiftedApp.Data.Models.Items;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HandsLiftedApp.Tests.Models.Items
{
    [TestClass]
    public class SlideBlockXmlTests
    {
        private static string ToXml<T>(T value)
        {
            using var ms = new MemoryStream();
            new XmlSerializer(typeof(T)).Serialize(ms, value);
            return System.Text.Encoding.UTF8.GetString(ms.ToArray());
        }

        private static T FromXml<T>(string xml)
        {
            using var reader = new StringReader(xml);
            return (T)new XmlSerializer(typeof(T)).Deserialize(reader)!;
        }

        [TestMethod]
        public void SlideBlockItem_RoundTrips_TitleLoopTimerHiddenAndSlides()
        {
            var block = new SlideBlockItem { Title = "Confession", IsLooping = true, SlideTransitionDurationMs = 250 };
            block.AutoAdvanceTimer.IsEnabled = true;
            block.Items.Add(new MediaGroupItem.MediaItem { SourceMediaFilePath = @"C:\Media\a.png", IsHidden = true });
            block.Items.Add(new MediaGroupItem.SlideItem());

            var xml = ToXml(block);
            Assert.AreEqual("SlideBlock", XDocument.Parse(xml).Root!.Name.LocalName);

            var loaded = FromXml<SlideBlockItem>(xml);
            Assert.AreEqual(block.UUID, loaded.UUID);
            Assert.AreEqual("Confession", loaded.Title);
            Assert.IsTrue(loaded.IsLooping);
            Assert.IsTrue(loaded.AutoAdvanceTimer.IsEnabled);
            Assert.AreEqual(250, loaded.SlideTransitionDurationMs);
            Assert.AreEqual(2, loaded.Items.Count);
            var media = (MediaGroupItem.MediaItem)loaded.Items[0];
            Assert.AreEqual(@"C:\Media\a.png", media.SourceMediaFilePath);
            Assert.IsTrue(media.IsHidden);
            Assert.IsInstanceOfType<MediaGroupItem.SlideItem>(loaded.Items[1]);
        }

        [TestMethod]
        public void SlideBlockReference_InPlaylist_RoundTrips_SlideBlockIdAndOwnUuid()
        {
            var reference = new SlideBlockReference { SlideBlockId = Guid.NewGuid(), SlideTransitionDurationMs = 100 };
            var playlist = new Playlist();
            playlist.Items.Add(reference);

            var loaded = FromXml<Playlist>(ToXml(playlist));

            var item = (SlideBlockReference)loaded.Items.Single();
            Assert.AreEqual(reference.SlideBlockId, item.SlideBlockId);
            Assert.AreEqual(reference.UUID, item.UUID);
            Assert.AreNotEqual(item.UUID, item.SlideBlockId);
            Assert.AreEqual(100, item.SlideTransitionDurationMs);
        }

        [TestMethod]
        public void SlideBlockItem_IsNotInPlaylistXmlIncludes()
        {
            var included = typeof(Playlist)
                .GetCustomAttributes(typeof(XmlIncludeAttribute), false)
                .Cast<XmlIncludeAttribute>()
                .Select(a => a.Type)
                .ToList();

            CollectionAssert.Contains(included, typeof(SlideBlockReference));
            CollectionAssert.DoesNotContain(included, typeof(SlideBlockItem));
        }

        [TestMethod]
        public void CreateItem_GenerateItem_SlideBlockFile_ReturnsSlideBlockItem()
        {
            var dir = Path.Combine(Path.GetTempPath(), "SlideBlockXmlTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var block = new SlideBlockItem { Title = "Welcome" };
                var path = Path.Combine(dir, "Welcome.slideblock.xml");
                File.WriteAllText(path, ToXml(block));

                var item = CreateItem.GenerateItem(path);

                Assert.IsInstanceOfType<SlideBlockItem>(item);
                Assert.AreEqual(block.UUID, item!.UUID);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
