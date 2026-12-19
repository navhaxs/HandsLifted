using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AsyncImageLoader;
using Avalonia.Media.Imaging;
using HandsLiftedApp.Utils;
using Serilog;

namespace HandsLiftedApp.Core.Utils
{
    public class ThumbnailImageLoader : IAsyncImageLoader
    {
        // Browsing a big folder (esp. on a network drive) asks for many thumbnails at once, and each
        // decode blocks a thread on IO. Cap how many run concurrently.
        // HANDSLIFTED_THUMB_CONCURRENCY=<n> overrides it (e.g. 1000 = effectively unthrottled, for A/B diagnostics).
        private static readonly int MaxConcurrentLoads =
            int.TryParse(Environment.GetEnvironmentVariable("HANDSLIFTED_THUMB_CONCURRENCY"), out var n) && n > 0 ? n : 3;
        private static readonly SemaphoreSlim LoadGate = new(MaxConcurrentLoads, MaxConcurrentLoads);

        private readonly IAsyncImageLoader _videoLoader;

        public ThumbnailImageLoader(IAsyncImageLoader videoLoader)
        {
            _videoLoader = videoLoader;
        }

        public async Task<Bitmap?> ProvideImageAsync(string url)
        {
            var ext = Path.GetExtension(url).TrimStart('.').ToLowerInvariant();
            var isVideo = Array.IndexOf(Constants.SUPPORTED_VIDEO, ext) >= 0;

            // pptx/pdf/folders etc. can never decode as a bitmap. Trying anyway reads the whole file
            // (hundreds of MB over a network share), saturates the share and stalls the UI thread
            // behind it, then throws. Answer "no thumbnail" without touching the disk.
            if (!isVideo && Array.IndexOf(Constants.SUPPORTED_IMAGE, ext) < 0)
            {
                return null;
            }

            var run = Stopwatch.StartNew();
            Bitmap? result = null;
            try
            {
                if (isVideo)
                {
                    StallDiagnostics.ThumbWaiting(1);
                    await LoadGate.WaitAsync().ConfigureAwait(false);
                    StallDiagnostics.ThumbWaiting(-1);
                    StallDiagnostics.ThumbInFlight(1);
                    try
                    {
                        if (LibraryThumbnailPipeline.IsStale(url)) return null;
                        result = await _videoLoader.ProvideImageAsync(url).ConfigureAwait(false);
                    }
                    finally
                    {
                        StallDiagnostics.ThumbInFlight(-1);
                        LoadGate.Release();
                    }
                }
                else
                {
                    result = await LibraryThumbnailPipeline.LoadAsync(url, LoadGate).ConfigureAwait(false);
                }

                return result;
            }
            finally
            {
                if (StallDiagnostics.Enabled)
                {
                    Log.Debug("[Diag] thumb {Kind} ok={Ok} total={Total}ms {Url}",
                        isVideo ? "video" : "image", result != null, run.ElapsedMilliseconds, url);
                }
            }
        }

        public void Dispose()
        {
            _videoLoader.Dispose();
        }
    }
}
