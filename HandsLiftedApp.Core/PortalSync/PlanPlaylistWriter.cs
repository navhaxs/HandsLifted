using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using HandsLiftedApp.Data.Models;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Portal;
using HandsLiftedApp.Utils;

namespace HandsLiftedApp.Core.PortalSync
{
    public sealed record PlanPlaylistResult(string FilePath, int ItemCount, IReadOnlyList<SlotIssue> Issues);

    /// <summary>
    /// Writes a service plan as an ordinary playlist file, so the existing load path (unsaved-changes prompt, theme migration,
    /// item instances, autosave) does the rest. A song slot whose song is not in this computer's library is left out and
    /// reported, since a reference to an unknown song cannot load; pull first.
    /// </summary>
    public static class PlanPlaylistWriter
    {
        /// <param name="media">Maps the pictures and videos of announcement / media slots to this computer's files (the portal cache,
        /// the Drive folder).</param>
        public static PlanPlaylistResult Write(PlanRecord plan, string folder, string scriptureTranslation, Func<Guid, bool> songIsKnown, MediaPathMap? media = null)
        {
            var built = PlanBuilder.Build(plan, scriptureTranslation, media);
            var issues = built.Issues.ToList();
            var items = new List<Item>();
            foreach (var item in built.Items)
            {
                if (item is SongItemReference song && !songIsKnown(song.SongId))
                {
                    issues.Add(new SlotIssue(song.UUID, song.Title, "This song is not in the local library yet (pull again, or add it)."));
                    continue;
                }

                items.Add(item);
            }

            var playlist = new Playlist { Title = $"{plan.Date:yyyy-MM-dd} {plan.Name}".Trim() };
            foreach (var item in items) playlist.Items.Add(item);

            Directory.CreateDirectory(folder);
            var path = UniquePath(folder, FilenameUtils.ReplaceInvalidChars(playlist.Title));
            using (var stream = new FileStream(path, FileMode.CreateNew))
            {
                new XmlSerializer(typeof(Playlist)).Serialize(stream, playlist);
            }

            return new PlanPlaylistResult(path, items.Count, issues);
        }

        // Never overwrite: an earlier playlist built from the same plan may since have been edited and saved.
        private static string UniquePath(string folder, string baseName)
        {
            for (var n = 1; ; n++)
            {
                var candidate = Path.Combine(folder, n == 1 ? $"{baseName}.xml" : $"{baseName} ({n}).xml");
                if (!File.Exists(candidate)) return candidate;
            }
        }
    }
}
