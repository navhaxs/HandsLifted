// HandsLiftedApp.Rendering/MediaPaths.cs
using System;

namespace HandsLiftedApp.Rendering;

public static class MediaPaths
{
    /// <summary>
    /// Repairs paths where the playlist serializer has mangled an avares:// URI into a Windows-style
    /// absolute path (e.g. "C:\...\avares:\Assembly\Assets\...").
    /// Returns the corrected avares:// URI, or the original path unchanged for normal files.
    /// </summary>
    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;

        var idx = path.IndexOf("avares:", StringComparison.OrdinalIgnoreCase);
        if (idx > 0)
        {
            var rest = path.Substring(idx + "avares:".Length)
                           .Replace('\\', '/')
                           .TrimStart('/');
            if (rest.Length == 0) return path; // malformed - return original unchanged
            return "avares://" + rest;
        }

        return path;
    }
}
