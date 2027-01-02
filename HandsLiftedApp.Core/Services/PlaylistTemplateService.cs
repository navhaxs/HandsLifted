using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace HandsLiftedApp.Core.Services
{
    /// <summary>
    /// Starts a new playlist file from an existing one. The copy goes next to the source, so the
    /// media paths stored relative to the playlist folder keep resolving. Only the title changes.
    /// </summary>
    public static class PlaylistTemplateService
    {
        /// <returns>Why <paramref name="title"/> cannot be used, or null if it can.</returns>
        public static string? Validate(string sourcePath, string title)
        {
            var name = title.Trim();

            if (name.Length == 0) return "Enter a title.";
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.'))
                return "That title can't be used as a file name.";
            if (!File.Exists(sourcePath)) return "The original playlist file can't be found.";
            if (File.Exists(TargetPath(sourcePath, name))) return "A playlist with that name already exists.";

            return null;
        }

        /// <returns>Path of the new playlist file.</returns>
        /// <exception cref="IOException">The title is not usable; an existing file is never overwritten.</exception>
        public static string Create(string sourcePath, string title)
        {
            if (Validate(sourcePath, title) is { } error) throw new IOException(error);

            var name = title.Trim();
            var document = XDocument.Load(sourcePath);
            var root = document.Root ?? throw new IOException("The original playlist file is empty.");

            var titleElement = root.Elements().FirstOrDefault(e => e.Name.LocalName == "Title");
            if (titleElement is null)
                root.AddFirst(new XElement(root.Name.Namespace + "Title", name));
            else
                titleElement.Value = name;

            var targetPath = TargetPath(sourcePath, name);
            using var stream = new FileStream(targetPath, FileMode.CreateNew);
            document.Save(stream);
            return targetPath;
        }

        private static string TargetPath(string sourcePath, string name) =>
            Path.Combine(Path.GetDirectoryName(sourcePath) ?? "", name + Path.GetExtension(sourcePath));
    }
}
