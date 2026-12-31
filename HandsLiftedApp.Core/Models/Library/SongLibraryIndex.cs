using System;
using System.IO;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Models.Library
{
    /// <summary>
    /// App-wide, UUID-keyed cache of library SongItems, shared across every configured
    /// SongLibrary. Playlist SongItemInstance facades resolve against this instead of
    /// holding song content locally, so an edit made from one playlist is immediately
    /// visible from any other playlist referencing the same song (write-through).
    ///
    /// The generic machinery lives in <see cref="LibraryItemIndex{T}"/>; this class only
    /// supplies how a song's MotionBackgroundVideoPath is stored.
    /// </summary>
    public class SongLibraryIndex : LibraryItemIndex<SongItem>
    {
        private sealed record SongSaveToken(string? AbsoluteMotionBgPath);

        /// <summary>Alias of <see cref="LibraryItemIndex{T}.Changed"/> (the song-specific name existing callers use).</summary>
        public IObservable<Guid> SongChanged => Changed;

        /// <summary>
        /// Resolves MotionBackgroundVideoPath to an absolute path (it's stored relative to the
        /// library directory on disk).
        /// </summary>
        protected override void OnRegistering(SongItem song, string libraryDirectory)
        {
            if (!string.IsNullOrEmpty(song.MotionBackgroundVideoPath))
            {
                song.MotionBackgroundVideoPath =
                    RelativeFilePathResolver.ToAbsolutePath(libraryDirectory, song.MotionBackgroundVideoPath);
            }
        }

        /// <summary>
        /// MotionBackgroundVideoPath is held in-memory as an absolute path; store it relative to
        /// the library directory so the file stays portable. <see cref="AfterSave"/> restores it.
        /// </summary>
        protected override object? BeforeSave(SongItem song, string libraryDirectory)
        {
            var absoluteMotionBgPath = song.MotionBackgroundVideoPath;
            if (!string.IsNullOrEmpty(absoluteMotionBgPath) && Path.IsPathFullyQualified(absoluteMotionBgPath))
            {
                song.MotionBackgroundVideoPath =
                    RelativeFilePathResolver.ToRelativePath(libraryDirectory, absoluteMotionBgPath);
            }

            return new SongSaveToken(absoluteMotionBgPath);
        }

        protected override void AfterSave(SongItem song, object? token)
        {
            // No token: BeforeSave never completed, so the song was not touched.
            if (token is SongSaveToken t)
                song.MotionBackgroundVideoPath = t.AbsoluteMotionBgPath;
        }
    }
}
