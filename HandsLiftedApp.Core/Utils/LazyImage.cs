using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using AsyncImageLoader;

namespace HandsLiftedApp.Core.Utils
{
    /// <summary>
    /// Viewport-gated replacement for <c>asyncImageLoader:ImageLoader.Source</c> on an <see cref="Image"/>.
    /// The thumbnail is only requested once the image is actually visible inside its scroll viewer, so a
    /// folder with hundreds of tiles only loads the ones on screen (plus whatever you scroll to). A tile
    /// that scrolls away before its load finished is released, so the pipeline skips the disk read.
    /// </summary>
    public static class LazyImage
    {
        public static readonly AttachedProperty<string?> SourceProperty =
            AvaloniaProperty.RegisterAttached<Image, string?>("Source", typeof(LazyImage));

        public static string? GetSource(Image image) => image.GetValue(SourceProperty);
        public static void SetSource(Image image, string? value) => image.SetValue(SourceProperty, value);

        private sealed class State
        {
            public string? Path;       // what the binding currently says
            public bool Visible;       // intersects the effective viewport
            public string? Requested;  // path we registered with the pipeline and handed to ImageLoader
        }

        private static readonly Dictionary<Image, State> States = new();

        static LazyImage()
        {
            SourceProperty.Changed.AddClassHandler<Image>((image, e) => OnSourceChanged(image, e.NewValue as string));
        }

        private static State GetState(Image image)
        {
            if (!States.TryGetValue(image, out var s))
            {
                s = new State();
                States[image] = s;
                image.EffectiveViewportChanged += OnViewportChanged;
                image.DetachedFromVisualTree += OnDetached;
            }

            return s;
        }

        private static void OnSourceChanged(Image image, string? path)
        {
            var s = GetState(image);
            s.Path = path;
            Apply(image, s);
        }

        private static void OnViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
        {
            if (sender is not Image image) return;
            var s = GetState(image);
            var vp = e.EffectiveViewport;
            s.Visible = vp.Width > 0 && vp.Height > 0;
            Apply(image, s);
        }

        private static void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (sender is not Image image || !States.TryGetValue(image, out var s)) return;

            Unrequest(image, s);
            image.EffectiveViewportChanged -= OnViewportChanged;
            image.DetachedFromVisualTree -= OnDetached;
            States.Remove(image);
        }

        private static void Apply(Image image, State s)
        {
            var wanted = s.Visible && !string.IsNullOrEmpty(s.Path) ? s.Path : null;

            if (s.Requested == wanted) return;

            if (s.Requested != null)
            {
                // Scrolled away, or the path changed. Only abandon an unfinished load: a tile that
                // already shows its thumbnail keeps it.
                if (wanted == null && !s.Visible && !string.IsNullOrEmpty(s.Path) && image.Source != null) return;
                Unrequest(image, s);
            }

            if (wanted != null)
            {
                LibraryThumbnailPipeline.Want(wanted);
                s.Requested = wanted;
                ImageLoader.SetSource(image, wanted);
            }
        }

        private static void Unrequest(Image image, State s)
        {
            if (s.Requested == null) return;
            LibraryThumbnailPipeline.Release(s.Requested);
            s.Requested = null;
            if (image.Source == null) ImageLoader.SetSource(image, null);
        }
    }
}
