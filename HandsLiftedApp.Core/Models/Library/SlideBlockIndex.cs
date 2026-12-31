using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Reactive.Disposables;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Data.Data.Models.Slides;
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
            // A custom slide's own edits (an element's text, an element added, a background) do not raise the
            // block's ContentChanged, so they are watched here, and re-hooked whenever the slide list changes.
            var nested = new NestedSlideWatch(block, () => NotifyChanged(id));
            EventHandler onContentAndRehook = (s, e) =>
            {
                nested.Rehook();
                onContent(s, e);
            };
            block.ContentChanged += onContentAndRehook;
            ((INotifyPropertyChanged)block).PropertyChanged += onProperty;
            _watches[id] = Disposable.Create(() =>
            {
                block.ContentChanged -= onContentAndRehook;
                ((INotifyPropertyChanged)block).PropertyChanged -= onProperty;
                nested.Dispose();
            });
        }

        /// <summary>Hooks every custom slide of a block, its element list and its elements; announces any change.</summary>
        private sealed class NestedSlideWatch : IDisposable
        {
            private readonly SlideBlockItem _block;
            private readonly Action _changed;
            private readonly List<CustomSlide> _slides = new();
            private readonly List<ObservableCollection<SlideElement>> _lists = new();
            private readonly List<SlideElement> _elements = new();

            public NestedSlideWatch(SlideBlockItem block, Action changed)
            {
                _block = block;
                _changed = changed;
                Rehook();
            }

            public void Rehook()
            {
                Unhook();
                foreach (var slide in _block.Items.OfType<MediaGroupItem.SlideItem>().Select(s => s.SlideData))
                {
                    if (slide == null || _slides.Contains(slide)) continue;
                    _slides.Add(slide);
                    slide.PropertyChanged += OnSlideChanged;
                    HookList(slide.SlideElements);
                }
            }

            private void HookList(ObservableCollection<SlideElement> list)
            {
                _lists.Add(list);
                list.CollectionChanged += OnListChanged;
                foreach (var element in list)
                {
                    if (_elements.Contains(element)) continue;
                    _elements.Add(element);
                    element.PropertyChanged += OnElementChanged;
                }
            }

            private void OnSlideChanged(object? sender, PropertyChangedEventArgs e)
            {
                // Replacing the element list, or switching the Calculated* views, are the only nested events
                // that need handling beyond "something changed".
                if (e.PropertyName == nameof(CustomSlide.SlideElements)) Rehook();
                _changed();
            }

            private void OnListChanged(object? sender, NotifyCollectionChangedEventArgs e)
            {
                Rehook();
                _changed();
            }

            private void OnElementChanged(object? sender, PropertyChangedEventArgs e)
            {
                // derived views follow a real property change that was announced already
                if (e.PropertyName?.StartsWith("Calculated", StringComparison.Ordinal) == true) return;
                _changed();
            }

            private void Unhook()
            {
                foreach (var slide in _slides) slide.PropertyChanged -= OnSlideChanged;
                foreach (var list in _lists) list.CollectionChanged -= OnListChanged;
                foreach (var element in _elements) element.PropertyChanged -= OnElementChanged;
                _slides.Clear();
                _lists.Clear();
                _elements.Clear();
            }

            public void Dispose() => Unhook();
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
