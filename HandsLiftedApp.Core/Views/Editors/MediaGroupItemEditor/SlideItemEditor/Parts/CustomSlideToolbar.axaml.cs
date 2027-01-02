using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Core.Services;

namespace HandsLiftedApp.Core.Views.Editors
{
    /// <summary>
    /// Contextual toolbar for the custom slide editor. Shows the sections that fit the current selection (nothing,
    /// a text element, an image element), binds formatting controls straight to the selected element, and raises
    /// *Requested events for everything else; the host runs the commands (<see cref="SlideElementCommands"/>) and
    /// reports its undo state back through <see cref="SetUndoState"/>.
    /// </summary>
    public partial class CustomSlideToolbar : UserControl
    {
        public static readonly StyledProperty<SlideElement?> SelectedElementProperty =
            AvaloniaProperty.Register<CustomSlideToolbar, SlideElement?>(nameof(SelectedElement));

        public static readonly StyledProperty<CustomSlide?> SlideProperty =
            AvaloniaProperty.Register<CustomSlideToolbar, CustomSlide?>(nameof(Slide));

        public static readonly StyledProperty<IReadOnlyList<TextRole>> AllowedRolesProperty =
            AvaloniaProperty.Register<CustomSlideToolbar, IReadOnlyList<TextRole>>(nameof(AllowedRoles),
                new[] { TextRole.None, TextRole.Body });

        /// <summary>
        /// The roles the role list offers. The default suits slides and slide blocks; a theme editor sets the roles
        /// of the layout being edited.
        /// </summary>
        public IReadOnlyList<TextRole> AllowedRoles
        {
            get => GetValue(AllowedRolesProperty);
            set => SetValue(AllowedRolesProperty, value);
        }

        /// <summary>The element being edited, or null when nothing is selected (the slide section shows).</summary>
        public SlideElement? SelectedElement
        {
            get => GetValue(SelectedElementProperty);
            set => SetValue(SelectedElementProperty, value);
        }

        /// <summary>The slide being edited (for the background colour / graphic section).</summary>
        public CustomSlide? Slide
        {
            get => GetValue(SlideProperty);
            set => SetValue(SlideProperty, value);
        }

        public event EventHandler? AddTextRequested;
        public event EventHandler? AddImageRequested;
        public event EventHandler? ReplaceImageRequested;
        public event EventHandler? FitImageRequested;
        public event EventHandler? DuplicateRequested;
        public event EventHandler? DeleteRequested;
        public event EventHandler? BringForwardRequested;
        public event EventHandler? SendBackwardRequested;
        public event EventHandler? UndoRequested;
        public event EventHandler? RedoRequested;
        public event EventHandler? ChangeBackgroundGraphicRequested;

        /// <summary>The user picked a role for the selected box (element, wanted role).</summary>
        public event Action<TextElement, TextRole>? RoleChangeRequested;

        /// <summary>The user picked a font weight for the selected box (element, wanted weight).</summary>
        public event Action<TextElement, SlideFontWeight>? WeightChangeRequested;

        private static List<string>? _systemFontFamilies;

        // The font box's items: the system fonts (filled on Loaded) plus, at the top, the selected element's own font
        // when it isn't installed (_extraFont), so the box can always show it.
        private readonly ObservableCollection<string> _fontItems = new();
        private bool _systemFontsLoaded;
        private string? _extraFont;
        private bool _syncingFont;
        private TextElement? _fontElement;

        public CustomSlideToolbar()
        {
            InitializeComponent();
            FontComboBox.ItemsSource = _fontItems;
            BuildRoleList();
            ((Flyout)WeightButton.Flyout!).Opening += (_, _) => BuildWeightList();
            SyncSections();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            SyncSections();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            WatchFontOf(null); // don't let a still-alive element keep this toolbar alive
        }

        /// <summary>Enables the Undo/Redo buttons and sets their tooltips (e.g. "Undo Move").</summary>
        public void SetUndoState(bool canUndo, bool canRedo, string? undoText, string? redoText)
        {
            UndoButton.IsEnabled = canUndo;
            RedoButton.IsEnabled = canRedo;
            ToolTip.SetTip(UndoButton, string.IsNullOrWhiteSpace(undoText) ? "Undo" : undoText);
            ToolTip.SetTip(RedoButton, string.IsNullOrWhiteSpace(redoText) ? "Redo" : redoText);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == SelectedElementProperty || change.Property == SlideProperty)
                SyncSections();
            else if (change.Property == AllowedRolesProperty)
                BuildRoleList();
        }

        // Section DataContexts are set here rather than through element-name path bindings, which go stale when the
        // selection changes (CLAUDE.md: "Element-name path bindings don't track intermediate object changes").
        private void SyncSections()
        {
            var element = SelectedElement;
            var text = element as TextElement;
            var image = element as ImageElement;

            // null first so the old element's bindings let go before the new one is attached
            TextSection.DataContext = null;
            TextSection.DataContext = text;
            TextSection.IsVisible = text != null;
            ShadowSettingsPanel.DataContext = text; // flyout content lives in its own popup
            WatchFontOf(text);
            SyncRole();

            ImageSection.DataContext = image;
            ImageSection.IsVisible = image != null;

            SelectionActions.IsVisible = element != null;

            SlideSection.DataContext = Slide;
            SlideSection.IsVisible = element == null;
        }

        // ---------------- scrolling ----------------

        private const double ScrollStep = 120;

        // Also raised when the content or the viewport changes size. Whether the arrows show depends on the toolbar's
        // own width, not the viewport's, which shrinks by the arrows themselves.
        private void ToolbarScroller_OnScrollChanged(object? sender, ScrollChangedEventArgs e) => SyncScrollArrows();

        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            SyncScrollArrows();
        }

        private void SyncScrollArrows()
        {
            var overflows = ToolbarScroller.Extent.Width > Bounds.Width + 0.5;
            ScrollLeftButton.IsVisible = overflows;
            ScrollRightButton.IsVisible = overflows;
            ScrollLeftButton.IsEnabled = ToolbarScroller.Offset.X > 0.5;
            ScrollRightButton.IsEnabled =
                ToolbarScroller.Offset.X < ToolbarScroller.Extent.Width - ToolbarScroller.Viewport.Width - 0.5;
        }

        private bool ScrollBy(double distance)
        {
            var max = Math.Max(0, ToolbarScroller.Extent.Width - ToolbarScroller.Viewport.Width);
            var x = Math.Clamp(ToolbarScroller.Offset.X + distance, 0, max);
            if (x == ToolbarScroller.Offset.X) return false;
            ToolbarScroller.Offset = new Vector(x, 0);
            return true;
        }

        private void ScrollLeftButton_OnClick(object? sender, RoutedEventArgs e) => ScrollBy(-ScrollStep);
        private void ScrollRightButton_OnClick(object? sender, RoutedEventArgs e) => ScrollBy(ScrollStep);

        private void RootPanel_OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
        {
            var delta = e.Delta.X != 0 ? e.Delta.X : e.Delta.Y;
            if (ScrollBy(-delta * ScrollStep / 2)) e.Handled = true;
        }

        // ---------------- font box ----------------
        // The box is one long-lived control reused for every selected element, so it is kept in step from here rather
        // than by a two-way SelectedItem binding: selecting an element only ever writes to the BOX, and only a user
        // pick (a non-null item that differs from the element's font) writes to the ELEMENT. A missing font is shown
        // as an extra item instead of being dropped, so it can never be replaced by null/default.

        private void WatchFontOf(TextElement? element)
        {
            if (!ReferenceEquals(_fontElement, element))
            {
                if (_fontElement != null) _fontElement.PropertyChanged -= FontElement_OnPropertyChanged;
                _fontElement = element;
                if (_fontElement != null) _fontElement.PropertyChanged += FontElement_OnPropertyChanged;
            }
            SyncFontBox();
            SyncWeight();
        }

        // the element's font can change elsewhere (undo, the code tab): show it
        private void FontElement_OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.PropertyName)
                || e.PropertyName == nameof(TextElement.FontFamilyAsText))
                SyncFontBox();
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(TextElement.Role))
                SyncRole();
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(TextElement.FontWeight))
                SyncWeight();
        }

        // ---------------- weight list ----------------
        // Like the role list, not bound: each pick is run by the host as one undo step.

        // only these can be saved in a slide (XmlSerializer writes the SlideFontWeight name)
        private static readonly (int Value, string Name)[] NamedWeights =
        {
            (100, "Thin"), (200, "Extra Light"), (300, "Light"), (350, "Semi Light"), (400, "Regular"), (500, "Medium"),
            (600, "Semi Bold"), (700, "Bold"), (800, "Extra Bold"), (900, "Black"), (950, "Extra Black"),
        };

        private static int Nearest(int weight) => NamedWeights.MinBy(w => Math.Abs(w.Value - weight)).Value;

        /// <summary>
        /// The weights to offer: those of the font, plus the box's own so that it is never silently changed. A font
        /// with no known weights (not installed) offers Regular and Bold.
        /// </summary>
        internal static IReadOnlyList<int> WeightOptions(IEnumerable<int> fontWeights, int current)
        {
            var weights = fontWeights.Select(Nearest).ToList();
            if (weights.Count == 0) weights = new List<int> { 400, 700 };
            return weights.Append(current).Distinct().OrderBy(w => w).ToList();
        }

        private void BuildWeightList()
        {
            WeightList.Children.Clear();
            if (_fontElement == null) return;

            var current = (int)_fontElement.FontWeight;
            var ofFont = FontCatalog.Weights(_fontElement.FontFamilyAsText).Select(Nearest).ToHashSet();
            foreach (var weight in WeightOptions(ofFont, current))
            {
                var name = $"{NamedWeights.Single(w => w.Value == weight).Name} ({weight})";
                var item = new RadioButton
                {
                    Classes = { "editorToggle" },
                    Content = ofFont.Count > 0 && !ofFont.Contains(weight) ? $"{name}, not in this font" : name,
                    Tag = (SlideFontWeight)weight,
                    IsChecked = weight == current,
                    Focusable = false,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                item.Click += WeightItem_OnClick;
                WeightList.Children.Add(item);
            }
        }

        private void SyncWeight()
        {
            var weight = (int)(_fontElement?.FontWeight ?? SlideFontWeight.Normal);
            WeightLabel.Text = weight.ToString();
            ToolTip.SetTip(WeightButton, $"Font weight: {NamedWeights.Single(w => w.Value == Nearest(weight)).Name}");
        }

        private void WeightItem_OnClick(object? sender, RoutedEventArgs e)
        {
            WeightButton.Flyout?.Hide();
            if (_fontElement != null && sender is Control { Tag: SlideFontWeight weight }
                && weight != _fontElement.FontWeight)
                WeightChangeRequested?.Invoke(_fontElement, weight);
        }

        // ---------------- role list ----------------
        // Not bound: giving one box a role takes it from another, which the host has to run as one undo step.

        private void BuildRoleList()
        {
            RoleList.Children.Clear();
            foreach (var role in AllowedRoles)
            {
                var item = new RadioButton
                {
                    Classes = { "editorToggle" },
                    Content = role.ToString(),
                    Tag = role,
                    Focusable = false,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                item.Click += RoleItem_OnClick;
                RoleList.Children.Add(item);
            }
            SyncRole();
        }

        private void SyncRole()
        {
            var role = _fontElement?.Role ?? TextRole.None;
            RoleButton.Classes.Set("roleSet", role != TextRole.None);
            ToolTip.SetTip(RoleButton, $"Placeholder role (used by themes): {role}");
            foreach (var item in RoleList.Children.OfType<RadioButton>())
                item.IsChecked = item.Tag is TextRole offered && offered == role;
        }

        private void RoleItem_OnClick(object? sender, RoutedEventArgs e)
        {
            RoleButton.Flyout?.Hide();
            if (_fontElement != null && sender is Control { Tag: TextRole role } && role != _fontElement.Role)
                RoleChangeRequested?.Invoke(_fontElement, role);
            SyncRole(); // the click ticked the item; the model has the last word
        }

        private void SyncFontBox()
        {
            var font = _fontElement?.FontFamilyAsText;
            _syncingFont = true;
            try
            {
                if (_extraFont != null && _extraFont != font)
                {
                    _fontItems.Remove(_extraFont);
                    _extraFont = null;
                }
                if (!string.IsNullOrEmpty(font) && !_fontItems.Contains(font))
                {
                    _fontItems.Insert(0, font);
                    _extraFont = font;
                }
                FontComboBox.SelectedItem = string.IsNullOrEmpty(font) ? null : font;
            }
            finally
            {
                _syncingFont = false;
            }
        }

        private void FontComboBox_OnLoaded(object? sender, RoutedEventArgs e)
        {
            if (!_systemFontsLoaded)
            {
                _systemFontsLoaded = true;
                // installed fonts plus the custom ones from the media library's Fonts folder
                _systemFontFamilies = FontCatalog.Families();

                _syncingFont = true;
                try
                {
                    // the shown font turned out to be installed: drop the extra copy first so the loop below
                    // lists it in its sorted place (it is then no longer an extra)
                    if (_extraFont != null && _systemFontFamilies.Contains(_extraFont))
                    {
                        _fontItems.Remove(_extraFont);
                        _extraFont = null;
                    }
                    var present = new HashSet<string>(_fontItems);
                    foreach (var name in _systemFontFamilies)
                        if (present.Add(name)) _fontItems.Add(name);
                }
                finally
                {
                    _syncingFont = false;
                }
            }
            SyncFontBox();
        }

        private void FontComboBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_syncingFont || _fontElement == null) return;
            if (FontComboBox.SelectedItem is not string picked || string.IsNullOrEmpty(picked)) return;
            if (picked == _fontElement.FontFamilyAsText) return;
            _fontElement.FontFamilyAsText = picked;
        }

        private void UndoButton_OnClick(object? sender, RoutedEventArgs e) => UndoRequested?.Invoke(this, EventArgs.Empty);
        private void RedoButton_OnClick(object? sender, RoutedEventArgs e) => RedoRequested?.Invoke(this, EventArgs.Empty);
        private void AddTextButton_OnClick(object? sender, RoutedEventArgs e) => AddTextRequested?.Invoke(this, EventArgs.Empty);
        private void AddImageButton_OnClick(object? sender, RoutedEventArgs e) => AddImageRequested?.Invoke(this, EventArgs.Empty);
        private void DuplicateButton_OnClick(object? sender, RoutedEventArgs e) => DuplicateRequested?.Invoke(this, EventArgs.Empty);
        private void DeleteButton_OnClick(object? sender, RoutedEventArgs e) => DeleteRequested?.Invoke(this, EventArgs.Empty);
        private void BringForwardButton_OnClick(object? sender, RoutedEventArgs e) => BringForwardRequested?.Invoke(this, EventArgs.Empty);
        private void SendBackwardButton_OnClick(object? sender, RoutedEventArgs e) => SendBackwardRequested?.Invoke(this, EventArgs.Empty);
        private void ReplaceImageButton_OnClick(object? sender, RoutedEventArgs e) => ReplaceImageRequested?.Invoke(this, EventArgs.Empty);
        private void FitImageButton_OnClick(object? sender, RoutedEventArgs e) => FitImageRequested?.Invoke(this, EventArgs.Empty);
        private void BackgroundGraphicButton_OnClick(object? sender, RoutedEventArgs e) => ChangeBackgroundGraphicRequested?.Invoke(this, EventArgs.Empty);
    }
}
