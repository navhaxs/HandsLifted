using Avalonia.Controls.Primitives;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Render.Skia;
using HandsLiftedApp.Core.Render.Skia.Builders;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Views.Editor;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.SlideElement;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using ReactiveUI;
using System.Collections.Generic;
using System.Linq;
using System;

namespace HandsLiftedApp.Core.Views.Designer
{
    public partial class SlideThemeDesigner : UserControl
    {
        private bool _suppressSelectionSync;

        private BaseSlideTheme? SelectedDesign =>
            generalDesignsListBox.SelectedItem as BaseSlideTheme
            ?? songDesignsListBox.SelectedItem as BaseSlideTheme
            ?? scriptureDesignsListBox.SelectedItem as BaseSlideTheme;

        private ListBox ListBoxFor(SlideThemeType type) => type switch
        {
            SlideThemeType.SongTheme => songDesignsListBox,
            SlideThemeType.ScriptureTheme => scriptureDesignsListBox,
            _ => generalDesignsListBox,
        };

        internal void SelectDesign(BaseSlideTheme design)
        {
            _suppressSelectionSync = true;
            try
            {
                generalDesignsListBox.SelectedItem = null;
                songDesignsListBox.SelectedItem = null;
                scriptureDesignsListBox.SelectedItem = null;
                ListBoxFor(design.Type).SelectedItem = design;
            }
            finally
            {
                _suppressSelectionSync = false;
            }
            SyncEditorToSelection();
        }

        /// <summary>
        /// Shows the theme's layouts as previews, with a button that opens the designer window, instead of editing them.
        /// </summary>
        public bool PreviewOnly { get; set; }

        /// <summary>The designer window last opened from here.</summary>
        internal SlideDesignerWindow? OpenedDesigner { get; private set; }

        private void OpenDesignerButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not MainViewModel vm) return;
            var window = new SlideDesignerWindow { DataContext = vm };
            window.Show();
            if (SelectedDesign is { } theme) window.ShowTheme(theme);
            OpenedDesigner = window;
        }

        /// <summary>Scales the edited slide to the room there is now.</summary>
        internal void FitLayout() => LayoutEditor.FindControl<CustomSlideDesigner>("VisualEditor")?.FitToView();

        // Previews follow a theme that may be edited continuously elsewhere (a drag in the designer window), so they
        // are redrawn once it settles. Running only between a change and the redraw, so it keeps nothing alive.
        private DispatcherTimer? _previewDelay;

        private void RefreshPreviewsLater()
        {
            if (_previewDelay == null)
            {
                _previewDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                _previewDelay.Tick += (_, _) =>
                {
                    _previewDelay.Stop();
                    Refresh();
                };
            }

            _previewDelay.Stop();
            _previewDelay.Start();
        }

        private void RefreshLayoutPreviews(BaseSlideTheme? theme)
        {
            var kinds = theme == null ? Array.Empty<ThemeLayoutKind>() : ThemeLayoutDrafts.KindsOf(theme.Type).ToArray();
            var shown = LayoutPreviews.Children.Select(c => (ThemeLayoutKind)c.Tag!);
            if (!shown.SequenceEqual(kinds))
            {
                LayoutPreviews.Children.Clear();
                foreach (var kind in kinds) LayoutPreviews.Children.Add(LayoutPreview(kind));
            }

            foreach (DockPanel preview in LayoutPreviews.Children)
            {
                var canvas = (SlideCanvas)((Panel)((Viewbox)preview.Children[1]).Child!).Children[0];
                canvas.Spec = ThemePreviewSpecBuilder.Build(theme!, (ThemeLayoutKind)preview.Tag!);
            }
        }

        private static DockPanel LayoutPreview(ThemeLayoutKind kind)
        {
            var caption = new TextBlock { Text = TabHeader(kind), HorizontalAlignment = HorizontalAlignment.Center };
            DockPanel.SetDock(caption, Dock.Top);
            var slide = new Panel { Width = 1920, Height = 1080, Children = { new SlideCanvas() } };
            return new DockPanel
            {
                Tag = kind,
                Children = { caption, new Viewbox { Child = slide, VerticalAlignment = VerticalAlignment.Top } },
            };
        }

        private void DesignsListBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelectionSync) return;
            if (sender is not ListBox changedListBox || changedListBox.SelectedItem is not BaseSlideTheme)
                return;

            _suppressSelectionSync = true;
            try
            {
                if (changedListBox != generalDesignsListBox) generalDesignsListBox.SelectedItem = null;
                if (changedListBox != songDesignsListBox) songDesignsListBox.SelectedItem = null;
                if (changedListBox != scriptureDesignsListBox) scriptureDesignsListBox.SelectedItem = null;
            }
            finally
            {
                _suppressSelectionSync = false;
            }
            SyncEditorToSelection();
        }

        public SlideThemeDesigner()
        {
            InitializeComponent();

            themeTypeComboBox.ItemsSource = Enum.GetValues<SlideThemeType>();

            backgroundModeComboBox.ItemsSource = Enum.GetValues<ThemeBackgroundMode>();

            // set explicitly, so that the editor never inherits the designer's view model as its slide
            LayoutEditor.DataContext = null;
            LayoutEditor.HistoryProvider = _ => _history;

            this.WhenAnyValue(v => v.generalDesignsListBox.ItemsSource)
                .Subscribe((x) =>
                {
                    if (SelectedDesign == null)
                    {
                        var first = (generalDesignsListBox.ItemsSource as System.Collections.IEnumerable)?
                            .Cast<BaseSlideTheme>().FirstOrDefault();
                        if (first != null)
                            SelectDesign(first);
                    }
                    SyncEditorToSelection();
                });

            generalDesignsListBox.DataContextChanged += (sender, args) => SyncEditorToSelection();

            AttachedToVisualTree += (_, _) =>
            {
                _onScreen = true;
                // closing a window does not take its content off the visual tree
                if (TopLevel.GetTopLevel(this) is Window window)
                {
                    window.Closed -= OnWindowClosed;
                    window.Closed += OnWindowClosed;
                }

                ActivateHistory();
                SyncEditorToSelection();
            };
            DetachedFromVisualTree += (_, _) => Detach();
            DataContextChanged += (_, _) => ActivateHistory();
        }

        private void OnWindowClosed(object? sender, EventArgs e) => Detach();

        // What is typed into an open text box belongs to the drafts, so it is committed before they go.
        private void Detach()
        {
            _onScreen = false;
            _previewDelay?.Stop();
            LayoutEditor.EndEditing();
            Watch(null);
            LayoutEditor.DataContext = null;
            _drafts?.Dispose();
            _drafts = null;
            DeactivateHistory();
        }

        // ---------------- layouts ----------------

        private ThemeLayoutDrafts? _drafts;
        private BaseSlideTheme? _shownTheme;
        private bool _onScreen;
        private bool _refreshPending;
        private bool _syncingTabs;

        internal static string TabHeader(ThemeLayoutKind kind) => kind switch
        {
            ThemeLayoutKind.SongTitle => "Song title",
            ThemeLayoutKind.Stanza => "Stanza",
            ThemeLayoutKind.FirstSlide => "First slide",
            ThemeLayoutKind.FollowingSlides => "Following slides",
            _ => "Slide",
        };

        // the same list each time, so that the toolbar only rebuilds its role list when the roles differ
        private static readonly TextRole[] BodyRoles = { TextRole.None, TextRole.Body };
        private static readonly TextRole[] TitleRoles = { TextRole.None, TextRole.Title, TextRole.Copyright };
        private static readonly TextRole[] FirstSlideRoles = { TextRole.None, TextRole.Header, TextRole.Body };

        private static TextRole[] RolesOf(ThemeLayoutKind kind) => kind switch
        {
            ThemeLayoutKind.SongTitle => TitleRoles,
            ThemeLayoutKind.FirstSlide => FirstSlideRoles,
            _ => BodyRoles,
        };

        private ThemeLayoutKind? SelectedKind => (LayoutTabs.SelectedItem as TabStripItem)?.Tag as ThemeLayoutKind?;

        private void SyncEditorToSelection()
        {
            // themes outlive the designer: off screen it watches none of them
            Watch(_onScreen ? SelectedDesign : null);
            Refresh();
        }

        private void Watch(BaseSlideTheme? theme)
        {
            if (ReferenceEquals(theme, _shownTheme)) return;
            if (_shownTheme != null) _shownTheme.PropertyChanged -= OnShownThemeChanged;
            _shownTheme = theme;
            if (theme != null) theme.PropertyChanged += OnShownThemeChanged;
        }

        // Any change can leave the editor's draft stale (an undo above all), and a stale draft drops what is edited in
        // it. Posted: an undo writes a theme one property at a time, and only the end result matters.
        private void OnShownThemeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (PreviewOnly)
            {
                RefreshPreviewsLater();
                return;
            }

            if (_refreshPending) return;
            _refreshPending = true;
            Dispatcher.UIThread.Post(() =>
            {
                _refreshPending = false;
                Refresh();
            });
        }

        private void Refresh()
        {
            var theme = _shownTheme;
            themeEditorPanel.DataContext = theme;
            LayoutPanel.IsVisible = theme != null && !PreviewOnly;
            PreviewOnlyPanel.IsVisible = theme != null && PreviewOnly;
            if (theme != null) KeepInItsList(theme);
            if (PreviewOnly)
            {
                RefreshLayoutPreviews(theme);
                return;
            }

            SyncTabs(theme);

            var kind = SelectedKind;
            CustomSlide? slide = null;
            if (_onScreen && theme != null && kind != null)
                slide = (_drafts ??= new ThemeLayoutDrafts()).For(theme, kind.Value);
            if (kind != null) LayoutEditor.Toolbar.AllowedRoles = RolesOf(kind.Value);
            if (!ReferenceEquals(LayoutEditor.DataContext, slide)) LayoutEditor.DataContext = slide;

            var other = OtherKind();
            CopyLayoutButton.IsVisible = other != null;
            if (other != null) CopyLayoutButton.Content = $"Copy from {TabHeader(other.Value)}";

            RefreshPreview();
        }

        // a change of type (or its undo) moves the theme to another list; the selection goes with it
        private void KeepInItsList(BaseSlideTheme theme)
        {
            var list = ListBoxFor(theme.Type);
            if (ReferenceEquals(list.SelectedItem, theme) || !ReferenceEquals(SelectedDesign, theme)) return;

            _suppressSelectionSync = true;
            try
            {
                generalDesignsListBox.SelectedItem = null;
                songDesignsListBox.SelectedItem = null;
                scriptureDesignsListBox.SelectedItem = null;
                list.SelectedItem = theme;
            }
            finally
            {
                _suppressSelectionSync = false;
            }
        }

        private void SyncTabs(BaseSlideTheme? theme)
        {
            var kinds = theme == null ? Array.Empty<ThemeLayoutKind>() : ThemeLayoutDrafts.KindsOf(theme.Type).ToArray();
            if (LayoutTabs.Items.Cast<TabStripItem>().Select(i => (ThemeLayoutKind)i.Tag!).SequenceEqual(kinds)) return;

            _syncingTabs = true;
            try
            {
                LayoutTabs.Items.Clear();
                foreach (var kind in kinds)
                    LayoutTabs.Items.Add(new TabStripItem { Content = TabHeader(kind), Tag = kind });
                LayoutTabs.SelectedIndex = kinds.Length > 0 ? 0 : -1;
            }
            finally
            {
                _syncingTabs = false;
            }
        }

        private void LayoutTabs_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (!_syncingTabs) Refresh();
        }

        private ThemeLayoutKind? OtherKind()
        {
            if (_shownTheme == null || SelectedKind is not { } selected) return null;
            var others = ThemeLayoutDrafts.KindsOf(_shownTheme.Type).Where(k => k != selected).ToList();
            return others.Count == 1 ? others[0] : null;
        }

        private void CopyLayoutButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (_drafts == null || _shownTheme is not { } theme || SelectedKind is not { } kind || OtherKind() is not { } other)
                return;

            LayoutEditor.EndEditing();
            var source = _drafts.For(theme, other);
            var target = _drafts.For(theme, kind);
            using (_history?.BeginBatch("Copy Layout"))
                ThemeLayoutDrafts.CopyLayout(source, target);
        }

        private void PreviewToggle_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
        {
            var preview = PreviewToggle.IsChecked == true;
            // the selection handles live in the window's adorner layer: they would stay over the preview
            if (preview) LayoutEditor.EndEditing();
            LayoutEditor.IsVisible = !preview;
            PreviewPanel.IsVisible = preview;
            RefreshPreview();
        }

        private void RefreshPreview() =>
            PreviewCanvas.Spec = PreviewToggle.IsChecked == true && _shownTheme != null && SelectedKind is { } kind
                ? ThemePreviewSpecBuilder.Build(_shownTheme, kind)
                : null;

        // ---------------- undo/redo ----------------
        // One history per window (see ThemeEditHistories): it covers edits to every theme, adding/removing themes and
        // "Set as default". It lives outside this control so taking the designer off screen doesn't lose it.

        private ThemeEditHistory? _history;
        private System.ComponentModel.PropertyChangedEventHandler? _historyHandler;
        private System.Collections.ObjectModel.ObservableCollection<BaseSlideTheme>? _watchedDesigns;

        private void ActivateHistory()
        {
            DeactivateHistory();
            if (DataContext is not MainViewModel vm || !this.IsAttachedToVisualTree()) return;

            var window = TopLevel.GetTopLevel(this);
            if (window == null) return;

            _history = ThemeEditHistories.Get(window, vm.Playlist.Designs);
            _historyHandler = (_, _) => RefreshUndoButtons();
            _history.Stack.PropertyChanged += _historyHandler;

            _watchedDesigns = _history.Themes;
            _watchedDesigns.CollectionChanged += OnDesignsChangedByUndo;
            RefreshUndoButtons();
            // assigning it again makes the editor take up the new history
            LayoutEditor.HistoryProvider = _ => _history;
        }

        private void DeactivateHistory()
        {
            if (_history != null && _historyHandler != null) _history.Stack.PropertyChanged -= _historyHandler;
            if (_watchedDesigns != null) _watchedDesigns.CollectionChanged -= OnDesignsChangedByUndo;
            _history = null;
            _historyHandler = null;
            _watchedDesigns = null;
            RefreshUndoButtons();
        }

        // An undo/redo that adds or removes a theme must leave the designer showing something sensible: bring a
        // restored theme into view, and move off a theme that undo just removed.
        private void OnDesignsChangedByUndo(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (_history is not { Stack.IsApplying: true }) return;

            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add
                && e.NewItems?.Count > 0 && e.NewItems[0] is BaseSlideTheme added)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => SelectDesign(added), Avalonia.Threading.DispatcherPriority.Background);
            }
            else if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    var themes = _history?.Themes;
                    if (themes == null || themes.Count == 0) return;
                    if (SelectedDesign == null || !themes.Contains(SelectedDesign)) SelectDesign(themes[0]);
                }, Avalonia.Threading.DispatcherPriority.Background);
            }
        }

        private void RefreshUndoButtons()
        {
            var stack = _history?.Stack;
            UndoButton.IsEnabled = stack?.CanUndo == true;
            RedoButton.IsEnabled = stack?.CanRedo == true;
            ToolTip.SetTip(UndoButton, stack?.UndoMenuText ?? "Undo");
            ToolTip.SetTip(RedoButton, stack?.RedoMenuText ?? "Redo");
        }

        // see CustomSlideEditor.IsGestureOpen
        private void UndoButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (!LayoutEditor.IsGestureOpen) _history?.Stack.Undo();
        }

        private void RedoButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (!LayoutEditor.IsGestureOpen) _history?.Stack.Redo();
        }

        /// <summary>Ctrl+Z / Ctrl+Y (or Ctrl+Shift+Z) for this window's theme history, unless a text box has focus (it keeps its own).</summary>
        protected override void OnKeyDown(Avalonia.Input.KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || _history == null) return;
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;

            var ctrl = (e.KeyModifiers & Avalonia.Input.KeyModifiers.Control) != 0;
            var shift = (e.KeyModifiers & Avalonia.Input.KeyModifiers.Shift) != 0;
            var alt = (e.KeyModifiers & Avalonia.Input.KeyModifiers.Alt) != 0;
            if (!ctrl || alt) return;

            var undo = e.Key == Avalonia.Input.Key.Z && !shift;
            var redo = e.Key == Avalonia.Input.Key.Y || (e.Key == Avalonia.Input.Key.Z && shift);
            if (!undo && !redo) return;

            e.Handled = true;
            if (LayoutEditor.IsGestureOpen) return;

            if (undo) _history.Stack.Undo();
            else _history.Stack.Redo();
        }

        /// <summary>Makes <paramref name="theme"/> the app-wide default of the given kind, as one undoable step.</summary>
        private void SetDefaultTheme(MainViewModel mainViewModel, DefaultThemeKind kind, BaseSlideTheme theme)
        {
            var action = new SetDefaultThemeAction(Globals.Instance.AppPreferences, mainViewModel.Playlist, kind,
                theme.Id, Globals.Instance.SaveAppPreferences);

            if (_history != null) _history.Stack.Execute(action);
            else action.Do();
        }

        private void MoveToGroup_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Control { DataContext: BaseSlideTheme item, Tag: string tagText } &&
                Enum.TryParse<SlideThemeType>(tagText, out var type))
            {
                item.Type = type;
                SelectDesign(item);
            }
        }

        private void SetDefaultSongTheme_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is MainViewModel mainViewModel && sender is Control control &&
                control.DataContext is BaseSlideTheme item)
            {
                // also clears this playlist's override of the default
                SetDefaultTheme(mainViewModel, DefaultThemeKind.Song, item);
            }
        }

        private void SetDefaultSongMotionTheme_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is MainViewModel mainViewModel && sender is Control control &&
                control.DataContext is BaseSlideTheme item)
            {
                SetDefaultTheme(mainViewModel, DefaultThemeKind.SongMotionBackground, item);
            }
        }

        private void SetDefaultScriptureTheme_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is MainViewModel mainViewModel && sender is Control control &&
                control.DataContext is BaseSlideTheme item)
            {
                SetDefaultTheme(mainViewModel, DefaultThemeKind.Scripture, item);
            }
        }

        private void RemoveItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is MainViewModel mainViewModel)
            {
                if (sender is Control control)
                {
                    if (control.DataContext is BaseSlideTheme item)
                    {
                        var prefs = Globals.Instance.AppPreferences;
                        var playlist = mainViewModel.Playlist;
                        if (item.Id == prefs?.DefaultTheme?.Id
                            || item.Id == prefs?.DefaultSongThemeId
                            || item.Id == prefs?.DefaultSongMotionThemeId
                            || item.Id == prefs?.DefaultScriptureThemeId
                            || item.Id == playlist.DefaultSongThemeId
                            || item.Id == playlist.DefaultSongMotionThemeId
                            || item.Id == playlist.DefaultScriptureThemeId)
                        {
                            MessageBus.Current.SendMessage(new MessageWindowViewModel()
                                { Title = "Cannot remove a theme that is set as a default" });
                        }
                        else if (mainViewModel.Playlist.Designs.Count > 1)
                        {
                            var remainingDesigns = mainViewModel.Playlist.Designs.Where(d => d.Id != item.Id).ToList();
                            mainViewModel.Playlist.Designs.Remove(item);
                            if (remainingDesigns.Count > 0)
                                SelectDesign(remainingDesigns[0]);
                        }
                        else
                        {
                            MessageBus.Current.SendMessage(new MessageWindowViewModel()
                                { Title = "Must have at least one slide theme" });
                        }
                    }
                }
            }
        }

        private void AddItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is MainViewModel mainViewModel && sender is Button { Tag: string tagText } &&
                Enum.TryParse<SlideThemeType>(tagText, out var type))
            {
                var newTheme = new BaseSlideTheme { Type = type };
                mainViewModel.Playlist.Designs.Add(newTheme);
                SelectDesign(newTheme);
            }
        }

        private void DuplicateItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is MainViewModel mainViewModel)
            {
                if (sender is Control control)
                {
                    if (control.DataContext is BaseSlideTheme item)
                    {
                        var copy = new BaseSlideTheme();
                        copy.CopyFrom(item);
                        copy.Id = Guid.NewGuid();
                        copy.Name = $"{item.Name} (Copy)";
                        mainViewModel.Playlist.Designs.Add(copy);
                        SelectDesign(copy);
                    }
                }
            }
        }

        private async void ExportItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is MainViewModel mainViewModel)
            {
                if (sender is Control control)
                {
                    if (control.DataContext is BaseSlideTheme item)
                    {
                        var topLevel = TopLevel.GetTopLevel(this);
                        var xmlFileType = new FilePickerFileType("XML Document")
                        {
                            Patterns = new[] { "*.xml" },
                            MimeTypes = new[] { "text/xml" }
                        };

                        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                        {
                            Title = "Save File",
                            FileTypeChoices = new[] { xmlFileType }
                        });

                        if (file != null)
                        {
                            await using (var stream = await file.OpenWriteAsync())
                            {
                                // OpenWriteAsync may not truncate an existing file; stale trailing bytes would corrupt it.
                                stream.SetLength(0);
                                // Serialize with centralized utility and error handling
                                var ok = await Utils.SlideThemeXmlSerializer.TrySerializeAsync(item, stream);
                                if (!ok)
                                {
                                    MessageBus.Current.SendMessage(new MessageWindowViewModel()
                                    {
                                        Title = "Export failed",
                                        Content = "There was a problem writing the XML for this theme. Please check logs for details."
                                    });
                                }
                            }
                        }
                    }
                }
            }
        }

        private async void ImportItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (this.DataContext is MainViewModel mainViewModel)
            {
                var topLevel = TopLevel.GetTopLevel(this);
                var xmlFileType = new FilePickerFileType("XML Document")
                {
                    Patterns = new[] { "*.xml" },
                    MimeTypes = new[] { "text/xml" }
                };

                var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Save File",
                    FileTypeFilter = new[] { xmlFileType }
                });
                
                if (files.Count >= 1)
                {
                    await using var stream = await files[0].OpenReadAsync();

                    if (Utils.SlideThemeXmlSerializer.TryDeserialize(stream, out var theme) && theme != null)
                    {
                        if (mainViewModel.Playlist.Designs.Any(x => x.Id == theme.Id))
                            theme.Id = Guid.NewGuid();

                        mainViewModel.Playlist.Designs.Add(theme);
                        SelectDesign(theme);
                    }
                    else
                    {
                        MessageBus.Current.SendMessage(new MessageWindowViewModel()
                        {
                            Title = "Import failed",
                            Content = "There was a problem reading the XML for this theme. The file may be invalid or corrupted."
                        });
                    }
                }
            }
        }
    }
}
