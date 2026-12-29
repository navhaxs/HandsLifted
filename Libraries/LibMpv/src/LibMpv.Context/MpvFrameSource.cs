using System.Runtime.InteropServices;

namespace LibMpv.Client;

/// <summary>
/// Owns the software render context of one <see cref="MpvContext"/> and renders its video on a thread of its own, so
/// that nothing that shows or sends the picture has to wait for mpv. Consumers copy the latest finished frame.
/// </summary>
public sealed class MpvFrameSource
{
    private static readonly object Registry = new();
    private static readonly Dictionary<MpvContext, MpvFrameSource> Sources = new();

    /// <summary>
    /// The one source of <paramref name="context"/>, creating it if need be. Starting to render stops whatever the
    /// context was playing, so acquire before <c>loadfile</c>. Every call needs a matching <see cref="Release"/>.
    /// </summary>
    public static MpvFrameSource Acquire(MpvContext context)
    {
        lock (Registry)
        {
            if (!Sources.TryGetValue(context, out var source))
                Sources[context] = source = new MpvFrameSource(context);
            source._holders++;
            return source;
        }
    }

    private readonly MpvContext _context;
    private readonly AutoResetEvent _update = new(false);
    private readonly Thread _thread;
    private readonly object _frontGate = new();
    private IntPtr _front;
    private IntPtr _back;
    private long _version;
    private volatile bool _stopping;
    private int _holders;

    public int Width => 1920;
    public int Height => 1080;

    /// <summary>Bytes per row of a BGRA frame.</summary>
    public int Stride => Width * 4;

    /// <summary>Counts the finished frames; 0 until the first one.</summary>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>A new frame is ready. Raised on the render thread: hand over quickly and do not call mpv here.</summary>
    public event Action? FrameReady;

    private unsafe MpvFrameSource(MpvContext context)
    {
        _context = context;
        // mpv asks for 64-byte aligned buffers; zeroed so nothing random is ever shown.
        var size = (nuint)(Stride * Height);
        _front = (IntPtr)NativeMemory.AlignedAlloc(size, 64);
        _back = (IntPtr)NativeMemory.AlignedAlloc(size, 64);
        NativeMemory.Clear((void*)_front, size);
        NativeMemory.Clear((void*)_back, size);

        try
        {
            context.StartSoftwareRendering(OnUpdate);
        }
        catch
        {
            FreeBuffers();
            throw;
        }

        _thread = new Thread(RenderLoop) { IsBackground = true, Name = "MpvFrameSource" };
        _thread.Start();
    }

    /// <summary>Copies the latest frame (BGRA). False if there is none yet, or the source has been released.</summary>
    public unsafe bool CopyLatest(IntPtr destination, int destinationStride)
    {
        lock (_frontGate)
        {
            if (_version == 0 || _front == IntPtr.Zero) return false;

            for (var y = 0; y < Height; y++)
            {
                Buffer.MemoryCopy((void*)(_front + y * Stride), (void*)(destination + y * destinationStride),
                    destinationStride, Stride);
            }

            return true;
        }
    }

    /// <summary>When the last holder lets go, rendering stops (which also stops playback).</summary>
    public void Release()
    {
        lock (Registry)
        {
            if (_holders == 0 || --_holders > 0) return;
            Sources.Remove(_context);

            _stopping = true;
            _update.Set();
            var exited = _thread.Join(TimeSpan.FromSeconds(2));

            _context.UnregisterUpdateCallback(OnUpdate);
            _context.StopRendering();

            // A thread stuck inside mpv may still write to the buffers: leak them rather than crash.
            if (exited) FreeBuffers();
        }
    }

    // Called by mpv on a thread of its choosing; it must not call back into mpv.
    private void OnUpdate() => _update.Set();

    private void RenderLoop()
    {
        while (true)
        {
            _update.WaitOne();
            if (_stopping) return;

            try
            {
                if (!_context.SoftwareRender(Width, Height, _back, "bgra")) continue;

                lock (_frontGate)
                {
                    (_front, _back) = (_back, _front);
                    Interlocked.Increment(ref _version);
                }

                FrameReady?.Invoke();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError($"MpvFrameSource: rendering a frame failed: {ex}");
            }
        }
    }

    private unsafe void FreeBuffers()
    {
        lock (_frontGate)
        {
            NativeMemory.AlignedFree((void*)_front);
            NativeMemory.AlignedFree((void*)_back);
            _front = _back = IntPtr.Zero;
        }
    }
}
