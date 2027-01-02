#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Runtime.Serialization;
using System.Xml.Serialization;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.SlideElement;
using Newtonsoft.Json;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Data.SlideTheme
{
    /// <summary>The JSON form of a theme's layouts: see <see cref="BaseSlideTheme.LayoutsXml"/>.</summary>
    public class ThemeLayoutsDocument
    {
        public CustomSlide? SlideLayout { get; set; }
        public CustomSlide? SongTitleLayout { get; set; }
        public CustomSlide? StanzaLayout { get; set; }
        public CustomSlide? FirstSlideLayout { get; set; }
        public CustomSlide? FollowingSlidesLayout { get; set; }
    }

    // The theme's slide layouts. All are optional and null until a layout is edited; a theme without them is not
    // written any differently than before.
    public partial class BaseSlideTheme
    {
        /// <summary>
        /// Raised on the theme for any change to any layout, including inside one (an element added, moved, retyped).
        /// Whatever watches the theme for changes (re-render, repagination, thumbnails, saving) needs no watch of its own.
        /// </summary>
        public const string LayoutsPropertyName = "Layouts";

        private static readonly XmlSerializer LayoutSerializer = new(typeof(CustomSlide));
        private static readonly XmlSerializer LayoutsDocumentSerializer = new(typeof(ThemeLayoutsDocument));

        private CustomSlide? _slideLayout;
        private CustomSlide? _songTitleLayout;
        private CustomSlide? _stanzaLayout;
        private CustomSlide? _firstSlideLayout;
        private CustomSlide? _followingSlidesLayout;

        [DataMember, JsonIgnore]
        public CustomSlide? SlideLayout
        {
            get => _slideLayout;
            set => SetLayout(ref _slideLayout, value, nameof(SlideLayout));
        }

        [DataMember, JsonIgnore]
        public CustomSlide? SongTitleLayout
        {
            get => _songTitleLayout;
            set => SetLayout(ref _songTitleLayout, value, nameof(SongTitleLayout));
        }

        [DataMember, JsonIgnore]
        public CustomSlide? StanzaLayout
        {
            get => _stanzaLayout;
            set => SetLayout(ref _stanzaLayout, value, nameof(StanzaLayout));
        }

        [DataMember, JsonIgnore]
        public CustomSlide? FirstSlideLayout
        {
            get => _firstSlideLayout;
            set => SetLayout(ref _firstSlideLayout, value, nameof(FirstSlideLayout));
        }

        [DataMember, JsonIgnore]
        public CustomSlide? FollowingSlidesLayout
        {
            get => _followingSlidesLayout;
            set => SetLayout(ref _followingSlidesLayout, value, nameof(FollowingSlidesLayout));
        }

        /// <summary>
        /// All the layouts as one XML string, null when there are none. It is how JSON (appstate.json holds the built-in
        /// default theme) carries them: Newtonsoft cannot construct the abstract SlideElement.
        /// </summary>
        [XmlIgnore]
        [JsonProperty(LayoutsPropertyName, NullValueHandling = NullValueHandling.Ignore)]
        public string? LayoutsXml
        {
            get
            {
                if (_slideLayout == null && _songTitleLayout == null && _stanzaLayout == null
                    && _firstSlideLayout == null && _followingSlidesLayout == null)
                    return null;

                return Serialize(LayoutsDocumentSerializer, new ThemeLayoutsDocument
                {
                    SlideLayout = _slideLayout,
                    SongTitleLayout = _songTitleLayout,
                    StanzaLayout = _stanzaLayout,
                    FirstSlideLayout = _firstSlideLayout,
                    FollowingSlidesLayout = _followingSlidesLayout,
                });
            }
            set
            {
                ThemeLayoutsDocument? document = null;
                if (!string.IsNullOrEmpty(value))
                {
                    try
                    {
                        using var reader = new StringReader(value);
                        document = (ThemeLayoutsDocument?)LayoutsDocumentSerializer.Deserialize(reader);
                    }
                    catch (InvalidOperationException ex)
                    {
                        // appstate.json is read at startup without a net: lose the layouts, not the app
                        System.Diagnostics.Trace.TraceError($"Theme '{Name}': unreadable layouts ignored. {ex}");
                    }
                }

                SlideLayout = document?.SlideLayout;
                SongTitleLayout = document?.SongTitleLayout;
                StanzaLayout = document?.StanzaLayout;
                FirstSlideLayout = document?.FirstSlideLayout;
                FollowingSlidesLayout = document?.FollowingSlidesLayout;
            }
        }

        /// <summary>
        /// Sets all five layouts before anything is notified, so that a watcher (the undo history) sees one change.
        /// </summary>
        public void SetLayouts(CustomSlide? slide, CustomSlide? songTitle, CustomSlide? stanza,
            CustomSlide? firstSlide, CustomSlide? followingSlides)
        {
            var changed = new List<string>();

            void Assign(ref CustomSlide? field, CustomSlide? value, string propertyName)
            {
                if (ReferenceEquals(field, value)) return;
                field = value;
                changed.Add(propertyName);
            }

            Assign(ref _slideLayout, slide, nameof(SlideLayout));
            Assign(ref _songTitleLayout, songTitle, nameof(SongTitleLayout));
            Assign(ref _stanzaLayout, stanza, nameof(StanzaLayout));
            Assign(ref _firstSlideLayout, firstSlide, nameof(FirstSlideLayout));
            Assign(ref _followingSlidesLayout, followingSlides, nameof(FollowingSlidesLayout));
            if (changed.Count == 0) return;

            Rewatch();
            foreach (var propertyName in changed) this.RaisePropertyChanged(propertyName);
            this.RaisePropertyChanged(LayoutsPropertyName);
        }

        private void SetLayout(ref CustomSlide? field, CustomSlide? value, string propertyName)
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            Rewatch();
            this.RaisePropertyChanged(propertyName);
            this.RaisePropertyChanged(LayoutsPropertyName);
        }

        private static string Serialize(XmlSerializer serializer, object value)
        {
            using var writer = new StringWriter();
            serializer.Serialize(writer, value);
            return writer.ToString();
        }

        private static CustomSlide? CopyLayout(CustomSlide? from, CustomSlide? into)
        {
            if (from == null) return null;

            using var reader = new StringReader(Serialize(LayoutSerializer, from));
            var clone = (CustomSlide)LayoutSerializer.Deserialize(reader)!;
            if (into == null) return clone;

            // keep the target's object: an open editor holds on to it
            into.BackgroundArgb = clone.BackgroundArgb;
            into.BackgroundGraphicFilePath = clone.BackgroundGraphicFilePath;
            into.BackgroundOpacity = clone.BackgroundOpacity;
            into.SlideElements.Clear();
            foreach (var element in clone.SlideElements) into.SlideElements.Add(element);
            return into;
        }

        private void CopyLayoutsFrom(BaseSlideTheme other)
        {
            SlideLayout = CopyLayout(other.SlideLayout, SlideLayout);
            SongTitleLayout = CopyLayout(other.SongTitleLayout, SongTitleLayout);
            StanzaLayout = CopyLayout(other.StanzaLayout, StanzaLayout);
            FirstSlideLayout = CopyLayout(other.FirstSlideLayout, FirstSlideLayout);
            FollowingSlidesLayout = CopyLayout(other.FollowingSlidesLayout, FollowingSlidesLayout);
        }

        private static bool IsLayoutProperty(string name) => name is nameof(SlideLayout) or nameof(SongTitleLayout)
            or nameof(StanzaLayout) or nameof(FirstSlideLayout) or nameof(FollowingSlidesLayout) or nameof(LayoutsXml);

        // ---------------- watching what is inside the layouts ----------------

        private readonly List<Action> _unwatch = new();

        private void Rewatch()
        {
            foreach (var unwatch in _unwatch) unwatch();
            _unwatch.Clear();

            foreach (var layout in new[]
                     {
                         _slideLayout, _songTitleLayout, _stanzaLayout, _firstSlideLayout, _followingSlidesLayout
                     })
            {
                if (layout == null) continue;

                Watch(layout);

                var elements = layout.SlideElements;
                if (elements == null) continue;
                elements.CollectionChanged += OnLayoutElementsChanged;
                _unwatch.Add(() => elements.CollectionChanged -= OnLayoutElementsChanged);
                foreach (var element in elements) Watch(element);
            }
        }

        private void Watch(INotifyPropertyChanged source)
        {
            source.PropertyChanged += OnLayoutPropertyChanged;
            _unwatch.Add(() => source.PropertyChanged -= OnLayoutPropertyChanged);
        }

        private void OnLayoutElementsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            Rewatch();
            this.RaisePropertyChanged(LayoutsPropertyName);
        }

        private void OnLayoutPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            // Derived views of other settings, recalculated asynchronously: no change of their own. LineHeight
            // exactly: LineHeightEm is a real setting.
            if (e.PropertyName != null
                && (e.PropertyName.StartsWith("Calculated", StringComparison.Ordinal)
                    || e.PropertyName == nameof(TextElement.LineHeight)))
                return;

            if (e.PropertyName == nameof(CustomSlide.SlideElements) && sender is CustomSlide) Rewatch();
            this.RaisePropertyChanged(LayoutsPropertyName);
        }
    }
}
