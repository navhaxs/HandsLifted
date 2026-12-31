using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Serilog;

namespace HandsLiftedApp.Core.Models.Library
{
    public sealed record MediaFile(string FullPath, string Name, string RelativeFolder, GlobalResultKind Kind);

    /// <summary>Lists the media files under a folder at any depth. Blocking: call it off the UI thread.</summary>
    internal static class MediaFileScanner
    {
        private const int MaxDepth = 16; // guards against a folder link that points back up the tree

        private static readonly ConcurrentDictionary<string, byte> WarnedMissing = new();

        public static IReadOnlyList<MediaFile> Scan(string root, string? excludedRelativeFolder)
        {
            var files = new List<MediaFile>();
            if (!Directory.Exists(root))
            {
                if (WarnedMissing.TryAdd(root, 0))
                    Log.Warning("Global search: folder [{Directory}] does not exist", root);
                return files;
            }

            var excluded = excludedRelativeFolder == null
                ? null
                : Path.GetFullPath(Path.Combine(root, excludedRelativeFolder));
            Walk(new DirectoryInfo(root), "", 0, excluded, files);
            return files;
        }

        private static void Walk(DirectoryInfo folder, string relative, int depth, string? excluded,
            List<MediaFile> files)
        {
            try
            {
                foreach (var file in folder.EnumerateFiles())
                {
                    if (file.Attributes.HasFlag(FileAttributes.Hidden)) continue;
                    var extension = file.Extension.TrimStart('.');
                    // Supported by the libraries, but nothing can turn one into a playlist item.
                    if (extension.Equals("odp", StringComparison.OrdinalIgnoreCase)) continue;
                    if (KindOf(extension) is { } kind)
                        files.Add(new MediaFile(file.FullName, file.Name, relative, kind));
                }

                if (depth >= MaxDepth) return;

                foreach (var child in folder.EnumerateDirectories())
                {
                    if (child.Attributes.HasFlag(FileAttributes.Hidden)) continue;
                    if (string.Equals(child.FullName, excluded, StringComparison.OrdinalIgnoreCase)) continue;
                    Walk(child, Path.Combine(relative, child.Name), depth + 1, excluded, files);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "Global search: could not read [{Directory}]", folder.FullName);
            }
        }

        private static GlobalResultKind? KindOf(string extension)
        {
            bool In(IEnumerable<string> set) => set.Contains(extension, StringComparer.OrdinalIgnoreCase);

            if (In(Constants.SUPPORTED_IMAGE)) return GlobalResultKind.Image;
            if (In(Constants.SUPPORTED_VIDEO)) return GlobalResultKind.Video;
            if (In(Constants.SUPPORTED_PDF)) return GlobalResultKind.Pdf;
            if (In(Constants.SUPPORTED_POWERPOINT)) return GlobalResultKind.PowerPoint;
            return null;
        }
    }
}
