using Avalonia.Media.Imaging;
using HandsLiftedApp.Data.Models.Items;
using ReactiveUI.Reactive;
using System;
using System.Reactive.Disposables;
using System.Linq;
using System.Reactive.Linq;
using System.Xml.Serialization;
using HandsLiftedApp.Core.Utils;
using DynamicData.Binding;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.RuntimeData;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.Thumbnail;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Data.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;

namespace HandsLiftedApp.Data.Slides
{
    public class SongSlideInstance : SongSlide, ISlideInstance, IRenderable
    {
        private Debouncer debounceDispatcher = new(200);

        // Subscriptions to things that outlive this slide; see WeakObservable.Weakly.
        private readonly CompositeDisposable _outliving = new();

        private static BaseSlideTheme ResolveTheme(Guid designId, bool hasMotionBackground)
        {
            return Globals.Instance.MainViewModel?.Playlist?.ResolveSongTheme(designId, hasMotionBackground)
                   ?? Globals.Instance.AppPreferences?.DefaultTheme
                   ?? new BaseSlideTheme();
        }

        public SongSlideInstance(SongItemInstance? parentSongItem, SongStanza? parentSongStanza, string id,
            string? text = null, string? label = null)
            : base(parentSongItem, parentSongStanza, id)
        {
            // Set text/label BEFORE subscriptions so initial WhenAnyValue emissions
            // carry the correct values; Skip(1) suppresses those initial emissions.
            if (text != null) Text = text;
            if (label != null) Label = label;

            Theme = ResolveTheme(parentSongItem?.Design ?? Guid.Empty, parentSongItem?.HasMotionBackground ?? false);

            _outliving.Add(parentSongItem is null ? Disposable.Empty : parentSongItem.WhenAnyValue(x => x.Design)
                .Weakly()
                .Skip(1)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(designId =>
                {
                    Theme = ResolveTheme(designId, parentSongItem?.HasMotionBackground ?? false);
                    RequestRender();
                }) ?? Disposable.Empty);

            // Motion background presence flips which playlist default applies when Design is
            // unset (Guid.Empty), so this must re-resolve Theme, not just re-render.
            _outliving.Add(parentSongItem is null ? Disposable.Empty : parentSongItem.WhenAnyValue(x => x.ResolvedMotionBackgroundVideoPath)
                .Weakly()
                .Skip(1)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(_ =>
                {
                    Theme = ResolveTheme(parentSongItem?.Design ?? Guid.Empty, parentSongItem?.HasMotionBackground ?? false);
                    RequestRender();
                }) ?? Disposable.Empty);

            // If Design is unset, this slide is riding whichever playlist default applies -
            // re-resolve whenever the user repoints one of the three playlist defaults.
            _outliving.Add(Globals.Instance.MainViewModel?.Playlist?.DefaultThemeAssignmentsChanged
                .Weakly()
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(_ =>
                {
                    var parent = ParentSongItem as SongItemInstance;
                    if ((parent?.Design ?? Guid.Empty) != Guid.Empty) return;
                    Theme = ResolveTheme(Guid.Empty, parent?.HasMotionBackground ?? false);
                    RequestRender();
                }) ?? Disposable.Empty);

            // A theme was added to or removed from the library (deleted - or put back by undo, as a new object with
            // the same Id): look the theme up again whatever Design says. Without this a slide keeps drawing with a
            // theme that was deleted, or with the stale copy of one that was restored.
            _outliving.Add(Globals.Instance.MainViewModel?.Playlist?.ThemeLibraryChanged
                .Weakly()
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(_ =>
                {
                    var parent = ParentSongItem as SongItemInstance;
                    var resolved = ResolveTheme(parent?.Design ?? Guid.Empty, parent?.HasMotionBackground ?? false);
                    if (ReferenceEquals(resolved, Theme)) return;
                    Theme = resolved;
                    RequestRender();
                }) ?? Disposable.Empty);

            this.WhenAnyValue(x => x.Theme)
                .Select(t => t?.WhenAnyPropertyChanged().Weakly() ?? Observable.Never<BaseSlideTheme?>())
                .SwitchLatest()
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(_ => RequestRender());

            this.WhenAnyValue(x => x.Text)
                .Skip(1)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(_ => RequestRender());
            
            _calculatedSlideThumbnailBadge = this.WhenAnyValue(x => x.Label, x => x.ParentSongStanza,
                    (label, parentSongStanza) =>
                    {
                        if (label != null && label.Length > 0)
                        {
                            return new SlideThumbnailBadge() { Label = label, Colour = parentSongStanza.Colour };
                        }

                        return null;
                    })
                    .ObserveOn(RxSchedulers.MainThreadScheduler)
                    .ToProperty(this, x => x.SlideThumbnailBadge);
        }

        private void RequestRender()
            => debounceDispatcher.Debounce(() => Globals.Instance.SlideRenderQueue.Enqueue(this));

        public void Render()
        {
            var spec = SongSlideSpecBuilder.Build(this);
            using var skBitmap = SlideRenderer.RenderToSKBitmap(spec);
            var cached = BitmapUtils.SKBitmapToAvalonia(skBitmap);
            var thumb = BitmapUtils.RenderThumbnail(spec);
            HandsLiftedApp.Core.Services.ThumbnailRenderSize.Track(this);
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                var oldCached = Cached;
                var oldThumbnail = Thumbnail;
                Cached = cached;
                Thumbnail = thumb;
                oldCached?.Dispose();
                oldThumbnail?.Dispose();
            }, Avalonia.Threading.DispatcherPriority.Background);
        }

        [XmlIgnore]
        public bool HasMotionBackground => (ParentSongItem as SongItemInstance)?.HasMotionBackground ?? false;

        private BaseSlideTheme? _theme;
        public BaseSlideTheme? Theme
        {
            get => _theme;
            set => this.RaiseAndSetIfChanged(ref _theme, value);
        }

        // refs

        Bitmap _cached;

        public Bitmap? Cached
        {
            get => _cached;
            set => this.RaiseAndSetIfChanged(ref _cached, value);
        }
        
        Bitmap _thumbnail;

        public Bitmap? Thumbnail
        {
            get => _thumbnail;
            set => this.RaiseAndSetIfChanged(ref _thumbnail, value);
        }
        

        private readonly ObservableAsPropertyHelper<SlideThumbnailBadge> _calculatedSlideThumbnailBadge;
        public SlideThumbnailBadge? SlideThumbnailBadge => _calculatedSlideThumbnailBadge.Value;
    }
}