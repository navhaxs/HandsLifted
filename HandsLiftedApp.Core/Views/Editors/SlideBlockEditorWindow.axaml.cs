using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Editors.FreeText;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Core.Views.Editors
{
    /// <summary>
    /// Edits one library slide block. The block is shared: every edit is written to the library file (by
    /// <c>SlideBlockIndex</c>) and shows up in every playlist that references it. History is this window's own: one
    /// stack for its own steps and the slide editor's.
    /// </summary>
    public partial class SlideBlockEditorWindow : Window
    {
        private static readonly Dictionary<Guid, SlideBlockEditorWindow> Open_ = new();

        // the slide list and the shown slide as they were when the running undo or redo started
        private IReadOnlyList<SlideStepSelection.Row>? _beforeStep;
        private int _shownBeforeStep;

        private ReflowViewModel? _reflowVm;

        public SlideBlockEditorWindow()
        {
            InitializeComponent();
            Closed += (_, _) =>
            {
                if (DataContext is SlideBlockEditorViewModel vm)
                {
                    if (Open_.TryGetValue(vm.Block.UUID, out var w) && ReferenceEquals(w, this))
                        Open_.Remove(vm.Block.UUID);
                    _reflowVm?.Dispose(); // first: disposing the view model swaps the slide list
                    vm.Dispose();
                }
            };
            ReflowMode.IsCheckedChanged += (_, _) => SetReflow(ReflowMode.IsChecked == true);
            Reflow.OpenSlide += index =>
            {
                SetReflow(false);
                Editor.SelectItem(index);
            };
        }

        internal bool IsReflow => Reflow.IsVisible;

        /// <summary>Switches between the slide editor and the Reflow view, keeping the same slide.</summary>
        internal void SetReflow(bool reflow)
        {
            if (reflow == IsReflow || _reflowVm == null) return;

            var strip = Editor.FindControl<ListBox>("Thumbstrip")!;
            CommitTyping();
            if (reflow)
                foreach (var editor in this.GetVisualDescendants().OfType<CustomSlideEditor>()) editor.EndEditing();
            var index = reflow ? strip.SelectedIndex : Reflow.CurrentIndex;

            Reflow.IsVisible = reflow;
            Editor.IsVisible = !reflow;
            (reflow ? ReflowMode : SlidesMode).IsChecked = true;

            if (reflow)
            {
                _reflowVm.Refresh(); // the slides' content may have changed in the slide editor
                Reflow.FocusRow(index);
            }
            else
            {
                Editor.SelectItem(index);
                // the focus was in the view just hidden: keep Ctrl+Z coming here
                Dispatcher.UIThread.Post(() => strip.ContainerFromIndex(strip.SelectedIndex)?.Focus(),
                    DispatcherPriority.Loaded);
            }
        }

        protected override void OnClosing(WindowClosingEventArgs e)
        {
            base.OnClosing(e);
            if (!e.Cancel) CommitTyping();
        }

        /// <summary>Opens the editor for a block, or brings the existing window for that block to the front.</summary>
        public static SlideBlockEditorWindow Open(SlideBlockItem block)
        {
            if (Open_.TryGetValue(block.UUID, out var existing))
            {
                existing.Activate();
                return existing;
            }

            var window = new SlideBlockEditorWindow { DataContext = new SlideBlockEditorViewModel(block) };
            window.Title = $"Slide block - {block.Title}";
            Open_[block.UUID] = window;
            window.Show();
            return window;
        }

        public static bool IsOpen(Guid blockId) => Open_.ContainsKey(blockId);

        internal static SlideBlockEditorWindow? Find(Guid blockId) => Open_.GetValueOrDefault(blockId);

        /// <summary>The group the window edits: its steps are on the window's own history.</summary>
        internal MediaGroupItem? Editing => (DataContext as SlideBlockEditorViewModel)?.Editing;

        /// <summary>
        /// Edits are saved to the library file by themselves (debounced); this writes right now and says where the
        /// file is, so it is clear the block already lives in the library.
        /// </summary>
        private void SaveButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not SlideBlockEditorViewModel vm) return;
            CommitTyping();
            Globals.Instance.SlideBlockIndex.SaveNow(vm.Block.UUID);
            var path = Globals.Instance.SlideBlockIndex.FilePathOf(vm.Block.UUID);
            SaveStatus.Text = path == null ? "Not in a library" : $"Saved to library: {System.IO.Path.GetFileName(path)}";
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            if (DataContext is SlideBlockEditorViewModel vm)
            {
                var path = Globals.Instance.SlideBlockIndex.FilePathOf(vm.Block.UUID);
                SaveStatus.Text = path == null ? "" : $"Saves automatically to: {System.IO.Path.GetFileName(path)}";

                // one history: the slide editor records on the same stack as the window's own steps
                CustomSlideEditHistories.UseSharedStack(this, vm.UndoStack);

                // the stack is the view model's, which belongs to this window: nothing to unsubscribe
                vm.UndoStack.Stepping += () =>
                {
                    _beforeStep = SlideStepSelection.Capture(vm.Block.Items);
                    _shownBeforeStep = IsReflow
                        ? Reflow.CurrentIndex
                        : Editor.FindControl<ListBox>("Thumbstrip")?.SelectedIndex ?? -1;
                };
                vm.UndoStack.Stepped += () => ShowChangedSlide(vm);
                vm.UndoStack.PropertyChanged += (_, _) => ShowUndoTips(vm.UndoStack);
                ShowUndoTips(vm.UndoStack);

                // after the handlers above: the rows refresh on Stepped too, and focus is posted until they have
                _reflowVm = new ReflowViewModel(vm.Editing);
                Reflow.Attach(_reflowVm);
            }
        }

        private void ShowUndoTips(UndoStack stack)
        {
            ToolTip.SetTip(UndoButton, $"{stack.UndoMenuText} (Ctrl+Z)");
            ToolTip.SetTip(RedoButton, $"{stack.RedoMenuText} (Ctrl+Y)");
        }

        // Selects the slide an undo or redo changed. Selecting rebuilds the slide editor, which may be the caller (its
        // toolbar button or its Ctrl+Z), so nothing of the old editor is used afterwards.
        private void ShowChangedSlide(SlideBlockEditorViewModel vm)
        {
            if (_beforeStep == null) return;
            var index = SlideStepSelection.Changed(_beforeStep, SlideStepSelection.Capture(vm.Block.Items),
                _shownBeforeStep);
            _beforeStep = null;

            var strip = Editor.FindControl<ListBox>("Thumbstrip");
            if (index == null || strip == null) return;

            if (IsReflow)
            {
                Editor.SelectItem(index.Value); // so switching back shows it
                Reflow.FocusRow(index.Value, int.MaxValue); // the end: the rows have not refreshed yet
                return;
            }

            if (strip.SelectedIndex == index) return;

            Editor.SelectItem(index.Value);
            // the focused control may have gone with the old slide: keep Ctrl+Z coming here
            Dispatcher.UIThread.Post(() => strip.ContainerFromIndex(index.Value)?.Focus(), DispatcherPriority.Loaded);
        }

        // see CustomSlideEditor.IsGestureOpen; the keys reach the window when the focus is outside the slide editor
        private bool IsDragging => this.GetVisualDescendants().OfType<CustomSlideEditor>().Any(x => x.IsGestureOpen);

        private void UndoButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (IsDragging) return;
            CommitTyping();
            (DataContext as SlideBlockEditorViewModel)?.UndoStack.Undo();
        }

        private void RedoButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (IsDragging) return;
            CommitTyping();
            (DataContext as SlideBlockEditorViewModel)?.UndoStack.Redo();
        }

        // the buttons take no focus, so an open text box (on the slide, or in Reflow) has not been written yet
        internal void CommitTyping()
        {
            foreach (var editor in this.GetVisualDescendants().OfType<CustomSlideEditor>()) editor.CommitInlineEdit();
            Reflow.CommitAll();
        }

        /// <summary>
        /// The playlist's history has just written these slides. Steps here that would write their old content back
        /// are dropped (as a slide's own history is, see <c>ExternalSlideEdit</c>). If one of them also moves, adds or
        /// removes slides (a Reflow split or merge), every step that finds slides by position goes with it: those left
        /// would hit the wrong slide.
        /// </summary>
        internal void OnSlidesRewritten(IReadOnlyList<CustomSlide> slides)
        {
            if (DataContext is not SlideBlockEditorViewModel vm) return;
            bool Stale(IUndoableAction a) => a is ISlideRewrite r && slides.Any(r.Rewrites);
            bool ByPosition(IUndoableAction a) => a is IPositionalAction p && p.AddressesItem(vm.Editing.UUID);

            var partly = vm.UndoStack.AnyStep(a => Stale(a) && ByPosition(a));
            vm.UndoStack.DiscardSteps(a => Stale(a) || partly && ByPosition(a));
            _reflowVm?.Refresh();
        }

        internal const string NoThemes = "No themes in this playlist";

        // A preview per theme of the layout that would be applied, grouped as in the theme pickers.
        private void ApplyThemeFlyout_OnOpening(object? sender, EventArgs e)
        {
            var flyout = (MenuFlyout)sender!;
            flyout.Items.Clear();
            var themes = Globals.Instance.MainViewModel?.Playlist?.Designs.ToList() ?? new List<BaseSlideTheme>();
            foreach (var type in ThemePickerItems.GroupOrder)
            {
                var group = themes.Where(t => t.Type == type).ToList();
                if (group.Count == 0) continue;

                flyout.Items.Add(ThemeLayoutMenu.Heading(ThemePickerItems.GroupTitle(type)));
                foreach (var theme in group)
                {
                    var kind = SlideThemeApplier.DefaultKind(theme.Type);
                    var tile = ThemeLayoutMenu.Tile(theme, kind, theme.Name);
                    tile.Click += (_, _) => ApplyTheme(theme, kind, AllSlides());
                    flyout.Items.Add(tile);
                }
            }

            if (flyout.Items.Count == 0) flyout.Items.Add(new MenuItem { Header = NoThemes, IsEnabled = false });
        }

        internal IReadOnlyList<CustomSlide> AllSlides() =>
            DataContext is SlideBlockEditorViewModel vm
                ? vm.Block.Items.OfType<MediaGroupItem.SlideItem>().Select(i => i.SlideData).ToList()
                : new List<CustomSlide>();

        /// <summary>Copies one layout of a theme onto <paramref name="slides"/>, as one step of this window's history.</summary>
        /// <returns>How many slides changed.</returns>
        internal int ApplyTheme(BaseSlideTheme theme, ThemeLayoutKind kind, IReadOnlyList<CustomSlide> slides)
        {
            if (DataContext is not SlideBlockEditorViewModel vm) return 0;

            // commit what is being typed, so it is part of the "before" state
            foreach (var editor in this.GetVisualDescendants().OfType<CustomSlideEditor>()) editor.EndEditing();
            Reflow.CommitAll();

            var changed = 0;
            try
            {
                changed = SlideThemeApply.Execute(vm.UndoStack, slides, theme, kind,
                    Globals.Instance.AppPreferences?.MediaLibraryPath);
                ApplyStatus.Text = changed switch
                {
                    0 => "Nothing to change",
                    1 => "Applied to 1 slide",
                    _ => $"Applied to {changed} slides",
                };
            }
            catch (Exception ex) when (ex is MediaLibraryNotConfiguredException or IOException
                                           or UnauthorizedAccessException)
            {
                Log.Error(ex, "Could not apply theme {Theme}", theme.Name);
                ApplyStatus.Text = "Couldn't apply the theme";
                MessageBus.Current.SendMessage(new MessageWindowViewModel
                    { Title = "Couldn't apply the theme", Content = ex.Message });
            }

            _reflowVm?.Refresh();

            // so that Ctrl+Z still reaches this window's history
            if (IsReflow)
            {
                var row = Reflow.CurrentIndex;
                Reflow.FocusRow(row, row < 0 ? 0 : _reflowVm!.Rows[row].Draft.Length);
                return changed;
            }

            // (the ListBox itself takes no focus; its selected item does)
            var strip = Editor.FindControl<ListBox>("Thumbstrip");
            strip?.ContainerFromIndex(strip.SelectedIndex)?.Focus();
            return changed;
        }

        /// <summary>Ctrl+Z = undo; Ctrl+Y or Ctrl+Shift+Z = redo. A focused text box keeps its own Ctrl+Z.</summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || DataContext is not SlideBlockEditorViewModel vm) return;
            if (FocusManager?.GetFocusedElement() is TextBox) return;

            var ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
            var shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
            var alt = (e.KeyModifiers & KeyModifiers.Alt) != 0;
            if (!ctrl || alt) return;

            var undo = e.Key == Key.Z && !shift;
            var redo = e.Key == Key.Y || (e.Key == Key.Z && shift);
            if (!undo && !redo) return;

            e.Handled = true;
            if (IsDragging) return;
            CommitTyping();

            if (undo) vm.UndoStack.Undo();
            else vm.UndoStack.Redo();
        }
    }
}
