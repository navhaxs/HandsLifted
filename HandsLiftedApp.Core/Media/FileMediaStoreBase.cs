using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using HandsLiftedApp.Portal;

namespace HandsLiftedApp.Core.Media
{
    /// <summary>Shared behaviour of the stores whose media are plain files: subclasses only say where a ref's file is.</summary>
    public abstract class FileMediaStoreBase : IMediaStore
    {
        /// <summary>The absolute file path for the ref, or null when this store cannot place it. The file need not exist.</summary>
        protected abstract string? ResolvePath(MediaRef media);

        public virtual bool IsAvailableLocally(MediaRef media) => TryGetLocalPath(media) != null;

        public virtual string? TryGetLocalPath(MediaRef media)
        {
            var path = ResolvePath(media);
            return path != null && File.Exists(path) ? path : null;
        }

        public virtual Task<Stream?> OpenAsync(MediaRef media, CancellationToken cancellationToken = default)
        {
            var path = TryGetLocalPath(media);
            Stream? stream = path == null
                ? null
                : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return Task.FromResult(stream);
        }

        public virtual Task EnsureLocalAsync(MediaRef media, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        {
            if (!IsAvailableLocally(media))
            {
                throw new FileNotFoundException($"Media '{media.Name}' is not available.", ResolvePath(media));
            }

            progress?.Report(1);
            return Task.CompletedTask;
        }

        public virtual async Task<MediaStatus> CheckAsync(MediaRef media, bool verifyChecksum = false, CancellationToken cancellationToken = default)
        {
            var path = TryGetLocalPath(media);
            if (path == null)
            {
                return MediaStatus.Missing;
            }

            if (!verifyChecksum || string.IsNullOrWhiteSpace(media.Md5))
            {
                return MediaStatus.Ok;
            }

            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var hash = await MD5.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
            return string.Equals(Convert.ToHexString(hash), media.Md5.Trim(), StringComparison.OrdinalIgnoreCase)
                ? MediaStatus.Ok
                : MediaStatus.ChecksumMismatch;
        }
    }
}
