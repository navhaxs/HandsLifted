// UI-free (SkiaSharp + BCL only). Fonts the user dropped into a folder, outside the OS font list.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Serilog;
using SkiaSharp;

namespace HandsLiftedApp.Rendering;

/// <summary>
/// The typefaces found in one folder (and its subfolders): <c>.ttf</c>, <c>.otf</c>, <c>.ttc</c>, <c>.otc</c>. The
/// family name, weight and slant come from the font file itself, not the file name. <see cref="Open"/> hands out a
/// fresh <see cref="SKTypeface"/> on every call (the <see cref="IFontProvider"/> contract); the file's bytes are read
/// once, lazily, and shared, so the font file is never locked and repeated lookups stay cheap.
/// </summary>
public sealed class CustomFontRegistry
{
    public static readonly string[] FontExtensions = { ".ttf", ".otf", ".ttc", ".otc" };

    // A collection file holds several faces; a plain font has exactly one, at index 0.
    private const int MaxFacesPerFile = 64;

    private sealed class FontFile
    {
        public FontFile(string path) => Path = path;
        public string Path { get; }
        private SKData? _data;

        public SKData? Data()
        {
            lock (this)
            {
                if (_data != null) return _data;
                try
                {
                    _data = SKData.CreateCopy(File.ReadAllBytes(Path));
                }
                catch (Exception ex)
                {
                    // deleted or unreadable since the scan: the font is then treated as missing
                    Log.Warning(ex, "Custom fonts: cannot read [{Path}], using the fallback font", Path);
                }
                return _data;
            }
        }
    }

    private sealed record Face(FontFile File, int Index, int Weight, bool Italic, string Family);

    private sealed class Snapshot
    {
        public Dictionary<string, List<Face>> Families { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private Snapshot _snapshot = new();

    /// <summary>Raised (on the thread that called <see cref="Load"/>) after the set of fonts was replaced.</summary>
    public event EventHandler? Changed;

    /// <summary>The folder last loaded, or null.</summary>
    public string? Folder { get; private set; }

    /// <summary>Family names of the loaded fonts, sorted.</summary>
    public IReadOnlyList<string> Families =>
        _snapshot.Families.Values.Select(l => l[0].Family).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    public bool HasFamily(string family) => !string.IsNullOrEmpty(family) && _snapshot.Families.ContainsKey(family);

    /// <summary>The weights (100-900) that <paramref name="family"/> has a face for; empty if it is not loaded.</summary>
    public IReadOnlyCollection<int> WeightsOf(string family) =>
        _snapshot.Families.TryGetValue(family ?? "", out var faces)
            ? faces.Select(f => f.Weight).Distinct().OrderBy(w => w).ToList()
            : Array.Empty<int>();

    /// <summary>
    /// Replaces the loaded fonts with those in <paramref name="folder"/> (null or missing folder: none). A file that is
    /// not a usable font is skipped.
    /// </summary>
    public void Load(string? folder)
    {
        var snapshot = new Snapshot();
        var stopwatch = Stopwatch.StartNew();
        Folder = folder;
        var fileCount = 0;
        var skipped = new List<string>();

        if (string.IsNullOrWhiteSpace(folder))
        {
            Log.Information("Custom fonts: no folder (no media library set), none loaded");
        }
        else if (!Directory.Exists(folder))
        {
            Log.Information("Custom fonts: folder [{Folder}] does not exist, none loaded", folder);
        }
        else
        {
            IReadOnlyList<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                    .Where(p => FontExtensions.Contains(System.IO.Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Custom fonts: could not list [{Folder}]", folder);
                files = Array.Empty<string>();
            }

            fileCount = files.Count;
            foreach (var path in files)
            {
                if (!AddFile(snapshot, path)) skipped.Add(path);
            }
        }

        _snapshot = snapshot;
        FaceCount = snapshot.Families.Values.Sum(l => l.Count);
        SkippedFiles = skipped;

        if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            Log.Information(
                "Custom fonts: loaded {Faces} faces in {Families} families from {Files} files in [{Folder}] ({Skipped} skipped, {Ms} ms)",
                FaceCount, snapshot.Families.Count, fileCount, folder, skipped.Count, stopwatch.ElapsedMilliseconds);

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>How many faces (family + weight + slant) the last <see cref="Load"/> found.</summary>
    public int FaceCount { get; private set; }

    /// <summary>The font files of the last <see cref="Load"/> that held no usable font.</summary>
    public IReadOnlyList<string> SkippedFiles { get; private set; } = Array.Empty<string>();

    /// <returns>Whether the file held at least one usable face.</returns>
    private static bool AddFile(Snapshot snapshot, string path)
    {
        var file = new FontFile(path);
        var isCollection = System.IO.Path.GetExtension(path).EndsWith("c", StringComparison.OrdinalIgnoreCase);
        var found = 0;
        for (var index = 0; index < (isCollection ? MaxFacesPerFile : 1); index++)
        {
            SKTypeface? typeface = null;
            try
            {
                typeface = SKTypeface.FromFile(path, index);
                if (typeface == null) break;

                var family = typeface.FamilyName;
                if (string.IsNullOrWhiteSpace(family)) continue;
                var italic = typeface.FontSlant != SKFontStyleSlant.Upright;
                if (!snapshot.Families.TryGetValue(family, out var faces))
                    snapshot.Families[family] = faces = new List<Face>();
                faces.Add(new Face(file, index, typeface.FontWeight, italic, family));
                found++;
                Log.Debug("Custom fonts: [{Path}] -> {Family} weight {Weight}{Italic}",
                    path, family, typeface.FontWeight, italic ? " italic" : "");
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Custom fonts: failed to read [{Path}]", path);
                break;
            }
            finally
            {
                typeface?.Dispose();
            }
        }

        if (found == 0) Log.Warning("Custom fonts: [{Path}] is not a usable font file, skipped", path);
        return found > 0;
    }

    /// <summary>
    /// A new typeface for the best matching face of <paramref name="family"/> (same slant first, then the nearest
    /// weight), or null if the family is not loaded. The caller owns and disposes it.
    /// </summary>
    public SKTypeface? Open(string family, int weight, bool italic)
    {
        if (!_snapshot.Families.TryGetValue(family ?? "", out var faces)) return null;

        var face = faces
            .OrderBy(f => f.Italic == italic ? 0 : 1)
            .ThenBy(f => Math.Abs(f.Weight - weight))
            .First();

        var data = face.File.Data();
        return data == null ? null : SKTypeface.FromData(data, face.Index);
    }
}
