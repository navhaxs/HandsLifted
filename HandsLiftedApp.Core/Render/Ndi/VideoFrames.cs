using System;
using LibMpv.Client;
using Serilog;

namespace HandsLiftedApp.Core.Render.Ndi;

/// <summary>A hold on a playing video's frames (1920x1080 BGRA). Disposing it lets go.</summary>
public interface IVideoFrames : IDisposable
{
    /// <summary>Counts the finished frames; 0 until the first one.</summary>
    long Version { get; }

    bool CopyLatest(IntPtr destination, int destinationStride);

    /// <summary>Raised on the video's render thread.</summary>
    event Action? FrameReady;
}

/// <summary><see cref="IVideoFrames"/> over an <see cref="MpvFrameSource"/>.</summary>
public sealed class MpvVideoFrames : IVideoFrames
{
    private readonly MpvFrameSource _source;
    private bool _released;

    private MpvVideoFrames(MpvFrameSource source) => _source = source;

    /// <summary>Null if rendering cannot start. See <see cref="MpvFrameSource.Acquire"/> for when to call it.</summary>
    public static MpvVideoFrames? Acquire(MpvContext context)
    {
        try
        {
            return new MpvVideoFrames(MpvFrameSource.Acquire(context));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "[NDI] Cannot read the frames of a video");
            return null;
        }
    }

    public long Version => _source.Version;

    public bool CopyLatest(IntPtr destination, int destinationStride) => _source.CopyLatest(destination, destinationStride);

    public event Action? FrameReady
    {
        add => _source.FrameReady += value;
        remove => _source.FrameReady -= value;
    }

    public void Dispose()
    {
        if (_released) return;
        _released = true;
        _source.Release();
    }
}
