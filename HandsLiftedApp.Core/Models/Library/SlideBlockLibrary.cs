using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HandsLiftedApp.Comparer;
using HandsLiftedApp.Core.Models.Library.Config;
using HandsLiftedApp.Data.Models.Items;
using Serilog;

namespace HandsLiftedApp.Core.Models.Library
{
    /// <summary>
    /// A folder of slide block files (<c>*.slideblock.xml</c>). Each block is registered with
    /// <see cref="Globals.SlideBlockIndex"/> during the scan. The scan is synchronous (the files are
    /// small, and libraries are built before any playlist loads), so unlike songs there is no
    /// "index ready" wait.
    /// </summary>
    public class SlideBlockLibrary : Library
    {
        public const string FileSuffix = ".slideblock.xml";

        private readonly Dictionary<string, Guid> _idByPath = new(StringComparer.OrdinalIgnoreCase);

        public SlideBlockLibrary(LibraryConfig.LibraryDefinition config)
            : base(config, ConstructorMode.SkipRefresh)
        {
            Refresh();
        }

        protected override void Refresh()
        {
            var previouslyRegistered = _idByPath.Values.ToHashSet();
            _idByPath.Clear();
            Items.Clear();

            if (!Directory.Exists(Config.Directory))
            {
                Log.Warning("SlideBlockLibrary [{Label}] unavailable - directory [{Directory}] does not exist",
                    Config.Label, Config.Directory);
            }
            else
            {
                var files = new DirectoryInfo(Config.Directory).GetFiles("*" + FileSuffix, SearchOption.TopDirectoryOnly)
                    .Where(f => !f.Attributes.HasFlag(FileAttributes.Hidden))
                    .Select(f => f.FullName)
                    .OrderBy(x => x, new NaturalSortStringComparer(StringComparison.Ordinal));

                foreach (var path in files)
                {
                    SlideBlockItem? block;
                    try
                    {
                        block = CreateItem.GenerateItem(path) as SlideBlockItem;
                    }
                    catch (Exception ex)
                    {
                        Log.Warning(ex, "SlideBlockLibrary: failed to read {Path}", path);
                        continue;
                    }

                    if (block == null)
                    {
                        Log.Warning("SlideBlockLibrary: skipped {Path} - not a readable slide block", path);
                        continue;
                    }

                    Globals.Instance.SlideBlockIndex.RegisterFromScan(block, path, Config.Directory);
                    // RegisterFromScan may have adopted an id remembered for this path
                    _idByPath[path] = block.UUID;
                    Items.Add(new LibraryItem { FullFilePath = path });
                }
            }

            // Blocks this library listed before whose file is now gone: tell the playlists using them.
            var stillPresent = _idByPath.Values.ToHashSet();
            foreach (var id in previouslyRegistered.Where(id => !stillPresent.Contains(id)))
                Globals.Instance.SlideBlockIndex.Unregister(id);

            Log.Information("Refreshed SlideBlockLibrary [{Label}] - {Count} items", Config.Label, Items.Count);
        }

        /// <summary>The shared, live block a library entry stands for (null if it is not registered).</summary>
        public SlideBlockItem? Resolve(LibraryItem item) =>
            _idByPath.TryGetValue(item.FullFilePath, out var id) ? Globals.Instance.SlideBlockIndex.Resolve(id) : null;

        /// <summary>
        /// Renames a listed block: its file (keeping <see cref="FileSuffix"/>, without which the scan no
        /// longer sees it) and its title, which is what playlists show. Throws if the file cannot be moved.
        /// </summary>
        public void Rename(LibraryItem item, string newName)
        {
            var block = Resolve(item);
            var safeName = string.Concat(newName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var newPath = Path.Combine(Path.GetDirectoryName(item.FullFilePath)!, safeName + FileSuffix);
            if (newPath != item.FullFilePath)
            {
                File.Move(item.FullFilePath, newPath);
                // the index must learn the new path before the title change below schedules a save
                TriggerRefresh();
            }

            if (block == null) return;
            block.Title = newName;
            Globals.Instance.SlideBlockIndex.SaveNow(block.UUID);
        }

        /// <summary>Writes a new block into this library's folder, registers it and lists it. Returns the file path.</summary>
        public string CreateFile(SlideBlockItem block)
        {
            var path = Globals.Instance.SlideBlockIndex.ImportAndCache(block, Config.Directory);
            TriggerRefresh();
            return path;
        }
    }
}
