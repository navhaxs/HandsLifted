using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Portal;

namespace HandsLiftedApp.Core.Media
{
    /// <summary>
    /// Today's behaviour as a store: a ref's name is a path that is absolute, relative to the media library, or (legacy) relative to
    /// the playlist folder, resolved by <see cref="RelativeFilePathResolver"/>. <c>avares://</c> assets count as available but are
    /// not files, so <see cref="TryGetLocalPath"/> is null for them and <see cref="OpenAsync"/> reads them through the asset loader.
    /// </summary>
    public sealed class LocalDiskMediaStore : FileMediaStoreBase
    {
        private readonly Func<string?> _mediaLibraryPath;
        private readonly Func<string?> _playlistDirectory;

        public LocalDiskMediaStore(Func<string?> mediaLibraryPath, Func<string?>? playlistDirectory = null)
        {
            _mediaLibraryPath = mediaLibraryPath;
            _playlistDirectory = playlistDirectory ?? (() => null);
        }

        private static bool IsAvares(MediaRef media) =>
            media.Name.StartsWith("avares://", StringComparison.OrdinalIgnoreCase);

        protected override string? ResolvePath(MediaRef media)
        {
            if (media.Kind != MediaKind.Local || string.IsNullOrWhiteSpace(media.Name) || IsAvares(media))
            {
                return null;
            }

            return RelativeFilePathResolver.ToAbsoluteMediaPath(_mediaLibraryPath(), _playlistDirectory(), media.Name);
        }

        public override bool IsAvailableLocally(MediaRef media) =>
            media.Kind == MediaKind.Local && (IsAvares(media) ? AssetLoader.Exists(new Uri(media.Name)) : base.IsAvailableLocally(media));

        public override Task<Stream?> OpenAsync(MediaRef media, CancellationToken cancellationToken = default) =>
            IsAvares(media) && media.Kind == MediaKind.Local && AssetLoader.Exists(new Uri(media.Name))
                ? Task.FromResult<Stream?>(AssetLoader.Open(new Uri(media.Name)))
                : base.OpenAsync(media, cancellationToken);

        public override Task EnsureLocalAsync(MediaRef media, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        {
            if (IsAvares(media) && IsAvailableLocally(media))
            {
                progress?.Report(1);
                return Task.CompletedTask;
            }

            return base.EnsureLocalAsync(media, progress, cancellationToken);
        }

        public override async Task<MediaStatus> CheckAsync(MediaRef media, bool verifyChecksum = false, CancellationToken cancellationToken = default) =>
            IsAvares(media) ? (IsAvailableLocally(media) ? MediaStatus.Ok : MediaStatus.Missing) : await base.CheckAsync(media, verifyChecksum, cancellationToken).ConfigureAwait(false);
    }
}
