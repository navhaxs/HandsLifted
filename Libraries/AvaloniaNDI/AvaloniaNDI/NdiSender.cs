using System;
using System.Runtime.InteropServices;
using NewTek;
using NewTek.NDI;
using Serilog;

namespace AvaloniaNDI
{
    /// <summary>Somewhere to send video frames that a caller has rendered itself.</summary>
    public interface INdiFrameSink : IDisposable
    {
        /// <summary>False while nobody is watching, so the caller can skip rendering.</summary>
        bool HasReceivers { get; }

        /// <summary>
        /// Sends one frame of straight-alpha BGRA (RGBA on macOS). Blocks to keep to the frame rate, and is finished with
        /// <paramref name="pixels"/> when it returns.
        /// </summary>
        void SendVideo(IntPtr pixels, int width, int height, int stride);
    }

    /// <summary>
    /// One NDI source, without a UI control around it. <see cref="NDISendContainer"/> is the control that captures an
    /// Avalonia visual instead. Thread-safe.
    /// </summary>
    public sealed class NdiSender : INdiFrameSink
    {
        private const int FrameRateNumerator = 60000;
        private const int FrameRateDenominator = 1000;

        private readonly object _gate = new();
        private IntPtr _instance;
        private string? _name;
        private bool _available;
        private bool _disposed;

        /// <summary>
        /// Environment variable that, set to anything, keeps senders inert and the native library unloaded. NDI listens
        /// on every network interface, which headless tests must not do.
        /// </summary>
        public const string DisableVariable = "HANDSLIFTED_NO_NDI";

        public NdiSender()
        {
            if (Environment.GetEnvironmentVariable(DisableVariable) is { Length: > 0 })
            {
                Log.Information("[NDI] Sender disabled by {Variable}", DisableVariable);
                return;
            }

            try
            {
                _available = NDIlib.initialize();
                if (!_available)
                {
                    Log.Warning("[NDI] NDIlib.initialize() returned false - NDI output unavailable (unsupported CPU?)");
                    NDISendContainer.ReportInitializationFailed("The NDI library could not start (the CPU may not be supported).");
                }
            }
            catch (DllNotFoundException ex)
            {
                Log.Error(ex, "[NDI] Processing.NDI.Lib native DLL not found - NDI output disabled");
                NDISendContainer.ReportInitializationFailed("The NDI library (Processing.NDI.Lib) was not found.");
            }
        }

        /// <summary>The source name receivers see. Nothing is published until it is set; changing it republishes.</summary>
        public string? Name
        {
            get => _name;
            set
            {
                lock (_gate)
                {
                    if (_disposed || _name == value) return;
                    _name = value;
                    Destroy();
                    if (!_available || string.IsNullOrEmpty(value)) return;

                    var namePtr = UTF.StringToUtf8(value);
                    var description = new NDIlib.send_create_t
                    {
                        p_ndi_name = namePtr,
                        p_groups = IntPtr.Zero,
                        clock_video = true,
                        clock_audio = false
                    };
                    _instance = NDIlib.send_create(ref description);
                    Marshal.FreeHGlobal(namePtr);

                    if (_instance == IntPtr.Zero)
                        Log.Error("[NDI] send_create returned null for source '{Name}' - frames will be dropped", value);
                    else
                        Log.Information("[NDI] Created sender '{Name}'", value);
                }
            }
        }

        public bool HasReceivers
        {
            get
            {
                lock (_gate)
                    return _instance != IntPtr.Zero && NDIlib.send_get_no_connections(_instance, 0) > 0;
            }
        }

        public void SendVideo(IntPtr pixels, int width, int height, int stride)
        {
            lock (_gate)
            {
                if (_instance == IntPtr.Zero) return;

                var frame = new NDIlib.video_frame_v2_t
                {
                    xres = width,
                    yres = height,
                    FourCC = OperatingSystem.IsMacOS()
                        ? NDIlib.FourCC_type_e.FourCC_type_RGBA
                        : NDIlib.FourCC_type_e.FourCC_type_BGRA,
                    frame_rate_N = FrameRateNumerator,
                    frame_rate_D = FrameRateDenominator,
                    picture_aspect_ratio = width / (float)height,
                    frame_format_type = NDIlib.frame_format_type_e.frame_format_type_progressive,
                    timecode = NDIlib.send_timecode_synthesize,
                    p_data = pixels,
                    line_stride_in_bytes = stride,
                };
                NDIlib.send_send_video_v2(_instance, ref frame);
            }
        }

        // No NDIlib.destroy(): it is optional, and it would tear the library down for every sender in the process.
        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                Destroy();
            }
        }

        private void Destroy()
        {
            if (_instance == IntPtr.Zero) return;
            NDIlib.send_destroy(_instance);
            _instance = IntPtr.Zero;
        }
    }
}
