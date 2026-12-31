using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reactive.Disposables;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Models.SlideElement;

namespace HandsLiftedApp.Core.Models.Library
{
    /// <summary>
    /// App-wide, UUID-keyed cache of library slide blocks, shared across every configured
    /// SlideBlockLibrary. Playlist slide block instances resolve against it, so an edit to a
    /// block is immediately visible from every playlist referencing it (write-through).
    ///
    /// Media paths are held absolute in memory and stored relative to the media library on disk,
    /// the same rule playlists use (paths outside the media library stay absolute). Saving writes a
    /// rewritten <em>copy</em>, never the live block: rewriting the live paths would raise change
    /// notifications and so re-trigger the save that caused them.
    /// </summary>
    public sealed class SlideBlockIndex : LibraryItemIndex<SlideBlockItem>
    {
        protected override string FileExtension => ".slideblock.xml";

        protected override void OnRegistering(SlideBlockItem block, string libraryDirectory)
        {
            var mediaLibraryPath = Globals.Instance.AppPreferences?.MediaLibraryPath;
            foreach (var slot in PathSlots(block))
            {
                var path = slot.Get();
                if (string.IsNullOrEmpty(path)) continue;
                slot.Set(RelativeFilePathResolver.ToAbsoluteMediaPath(mediaLibraryPath, null, path));
            }

            Watch(block);
        }

        protected override void OnUnregistered(SlideBlockItem block)
        {
            if (_watches.TryRemove(block.UUID, out var watch)) watch.Dispose();
        }

        // Any in-place edit of a registered block (from an editor window, or a playlist item's own panels)
        // is announced and saved without every edit site having to remember to call NotifyChanged.
        // Attached after the path rewrite above, so loading never announces itself.
        private readonly ConcurrentDictionary<Guid, IDisposable> _watches = new();

        private void Watch(SlideBlockItem block)
        {
            var id = block.UUID;
            EventHandler onContent = (_, _) => NotifyChanged(id);
            PropertyChangedEventHandler onProperty = (_, e) =>
            {
                if (e.PropertyName is nameof(SlideBlockItem.Title) or nameof(SlideBlockItem.IsLooping)
                    or nameof(SlideBlockItem.SlideTransitionDurationMs))
                    NotifyChanged(id);
            };
            block.ContentChanged += onContent;
            ((INotifyPropertyChanged)block).PropertyChanged += onProperty;
            _watches[id] = Disposable.Create(() =>
            {
                block.ContentChanged -= onContent;
                ((INotifyPropertyChanged)block).PropertyChanged -= onProperty;
            });
        }

        // The disk form is produced on a copy (SerializableCopy), so there is nothing to undo.
        protected override object? BeforeSave(SlideBlockItem block, string libraryDirectory) => null;

        protected override void AfterSave(SlideBlockItem block, object? token)
        {
        }

        protected override SlideBlockItem SerializableCopy(SlideBlockItem block, string libraryDirectory)
        {
            // Item.Clone round-trips through XmlSerializer (deep copy) but gives the copy a new UUID.
            var copy = (SlideBlockItem)block.Clone();
            copy.UUID = block.UUID;
            foreach (var slot in PathSlots(copy))
            {
                var path = slot.Get();
                if (string.IsNullOrEmpty(path)) continue;
                slot.Set(HandsLiftedDocXmlSerializer.ToRelativePathIfUnderMediaLibrary(path));
            }

            return copy;
        }

        /// <summary>Every file path a block holds: media items, custom slide image elements and backgrounds.</summary>
        private static IEnumerable<(Func<string?> Get, Action<string?> Set)> PathSlots(SlideBlockItem block)
        {
            foreach (var item in block.Items)
            {
                switch (item)
                {
                    case MediaGroupItem.MediaItem media:
                        yield return (() => media.SourceMediaFilePath, v => media.SourceMediaFilePath = v);
                        break;
                    case MediaGroupItem.SlideItem slideItem:
                        var slide = slideItem.SlideData;
                        yield return (() => slide.BackgroundGraphicFilePath, v => slide.BackgroundGraphicFilePath = v);
                        foreach (var image in slide.SlideElements.OfType<ImageElement>())
                        {
                            var element = image;
                            yield return (() => element.FilePath, v => element.FilePath = v ?? "");
                        }

                        break;
                }
            }
        }
    }
}
