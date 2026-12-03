// HandsLiftedApp.Core/Render/Skia/AvaloniaRenderServices.cs
// The Avalonia-facing half of RenderServices: stays in Core when the rendering library is split out.
using System;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Platform;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Core.Render.Skia;

/// <summary>Plain files plus built-in <c>avares://</c> resources.</summary>
public sealed class AvaloniaAssetSource : FileAssetSource
{
    private static bool IsAvares(string path) => path.StartsWith("avares://", StringComparison.OrdinalIgnoreCase);

    // A missing avares resource throws from AssetLoader.Open (callers log and skip it), as before the seam existed.
    public override Stream? Open(string path) =>
        IsAvares(path) ? AssetLoader.Open(new Uri(path)) : base.Open(path);

    // Built-in resources never change, and are not probed for existence here.
    public override DateTime? GetStamp(string path) =>
        IsAvares(path) ? DateTime.MinValue : base.GetStamp(path);
}

internal static class AvaloniaRenderServices
{
    // Runs when the Core assembly loads, so the desktop app, the headless UI tests and the unit tests all get
    // avares:// support without depending on startup order.
#pragma warning disable CA2255 // module initializer in a library: intended
    [ModuleInitializer]
    internal static void Register() => RenderServices.Assets = new AvaloniaAssetSource();
#pragma warning restore CA2255
}
