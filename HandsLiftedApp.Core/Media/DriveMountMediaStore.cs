using System;
using System.IO;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Portal;

namespace HandsLiftedApp.Core.Media
{
    /// <summary>
    /// Media on Google Drive, reached through the Drive desktop mount: <see cref="MediaRef.DriveRelativePath"/> is resolved under the
    /// mount root. A path that would escape the root (".." or a rooted path) is treated as missing, never opened.
    /// </summary>
    public sealed class DriveMountMediaStore : FileMediaStoreBase
    {
        private readonly Func<string?> _mountRoot;

        public DriveMountMediaStore(Func<string?> mountRoot) => _mountRoot = mountRoot;

        protected override string? ResolvePath(MediaRef media)
        {
            var root = _mountRoot();
            if (media.Kind != MediaKind.Drive || string.IsNullOrWhiteSpace(media.DriveRelativePath)
                || root == null || !Path.IsPathFullyQualified(root))
            {
                return null;
            }

            var relative = media.DriveRelativePath.Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(relative))
            {
                return null;
            }

            var full = Path.GetFullPath(Path.Combine(root, relative));
            return RelativeFilePathResolver.IsUnderDirectory(root, full) ? full : null;
        }

        /// <summary>
        /// The real <see cref="MediaPathMap"/> for songs and themes on a machine with the Drive mount: a path under the mount root
        /// is published as a Drive ref (forward-slash relative path) and a Drive ref is turned back into this machine's path;
        /// everything else (library-relative paths, other drives) stays a Local ref, as before.
        /// </summary>
        public static MediaPathMap CreatePathMap(Func<string?> mountRoot) => new()
        {
            ToRef = path =>
            {
                var root = mountRoot();
                if (root != null && Path.IsPathFullyQualified(root) && Path.IsPathFullyQualified(path)
                    && RelativeFilePathResolver.IsUnderDirectory(root, path))
                {
                    var relative = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
                    return new MediaRef(MediaKind.Drive, Path.GetFileName(path), DriveRelativePath: relative);
                }

                return new MediaRef(MediaKind.Local, path);
            },
            ToPath = media =>
            {
                if (media.Kind != MediaKind.Drive)
                {
                    return media.Name;
                }

                var root = mountRoot();
                return root != null && media.DriveRelativePath != null
                    ? Path.Combine(root, media.DriveRelativePath.Replace('/', Path.DirectorySeparatorChar))
                    : media.DriveRelativePath ?? media.Name;
            },
        };
    }
}
