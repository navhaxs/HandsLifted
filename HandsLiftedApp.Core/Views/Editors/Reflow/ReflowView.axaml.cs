using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Confirmation;
using HandsLiftedApp.Data.Models.Items;
using Serilog;

namespace HandsLiftedApp.Core.Views.Editors.Reflow
{
    /// <summary>
    /// A slide block as text: one box per slide. Keys and focus only; the rows are <see cref="ReflowViewModel"/>'s and
    /// the edits <see cref="SlideReflow"/>'s. Every action writes unwritten typing first, as its own undo step.
    /// </summary>
    public partial class ReflowView : UserControl
    {
        private ReflowViewModel? _vm;
        private ReflowRow? _current;

        public ReflowView()
        {
            InitializeComponent();
            ConfirmMerge = ShowMergeConfirmation;
            // tunnel, so the keys arrive before the text box takes them
            AddHandler(KeyDownEvent, OnKeys, RoutingStrategies.Tunnel);
            AddHandler(GotFocusEvent, (_, e) => Remember(e.Source), RoutingStrategies.Bubble, handledEventsToo: true);
            AddHandler(PointerPressedEvent, (_, e) => Remember(e.Source), RoutingStrategies.Tunnel);
        }

        /// <summary>The last focused or clicked row, -1 if none.</summary>
        public int CurrentIndex => _current == null || _vm == null ? -1 : _vm.IndexOf(_current);

        /// <summary>Raised with the row's index on a double-click on its thumbnail.</summary>
        public event Action<int>? OpenSlide;

        /// <summary>Asks whether a merge that drops something may go ahead. Replaced by tests.</summary>
        internal Func<string, Task<bool>> ConfirmMerge { get; set; }

        public void Attach(ReflowViewModel vm)
        {
            _vm = vm;
            DataContext = vm;
        }

        public void CommitAll() => _vm?.CommitAll();

        /// <summary>
        /// Focuses the row's box with the cursor at <paramref name="caret"/> (at most the end of the text), or the row
        /// itself if it is locked. Posted: the row may not be laid out yet.
        /// </summary>
        public void FocusRow(int index, int caret = 0)
        {
            if (_vm == null || index < 0 || index >= _vm.Rows.Count) return;
            _current = _vm.Rows[index];

            Dispatcher.UIThread.Post(() =>
            {
                if (!IsEffectivelyVisible || index >= _vm.Rows.Count) return;
                UpdateLayout();
                var row = RowList.ContainerFromIndex(index)?.GetVisualDescendants().OfType<Border>()
                    .FirstOrDefault(b => b.Classes.Contains("row"));
                if (row == null) return;

                var box = row.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.IsEffectivelyVisible);
                if (box != null)
                {
                    box.Focus();
                    box.CaretIndex = Math.Min(caret, box.Text?.Length ?? 0);
                }
                else
                {
                    row.Focus();
                }

                row.BringIntoView();
                _current = _vm.Rows[index];
            }, DispatcherPriority.Loaded);
        }

        // the row the event came from: the thumbnail has a DataContext of its own, so look further up
        private static ReflowRow? RowOf(object? source)
        {
            for (var control = source as Control; control != null; control = control.GetVisualParent() as Control)
                if (control.DataContext is ReflowRow row)
                    return row;
            return null;
        }

        private void Remember(object? source)
        {
            if (RowOf(source) is { } row) _current = row;
        }

        private void OnKeys(object? sender, KeyEventArgs e)
        {
            if (_vm == null || e.Source is not TextBox { DataContext: ReflowRow row } box) return;
            var index = _vm.IndexOf(row);
            if (index < 0) return;
            // not with Alt: AltGr is Ctrl+Alt, and types characters on some layouts
            var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            var plain = e.KeyModifiers == KeyModifiers.None;
            var caretOnly = box.SelectionStart == box.SelectionEnd;
            var text = box.Text ?? "";

            if (ctrl && e.Key == Key.Enter)
            {
                // pasted text may hold \r\n; the split counts in \n
                var caret = SlideReflow.Normalize(text[..Math.Clamp(box.CaretIndex, 0, text.Length)]).Length;
                _vm.CommitAll();
                SlideReflow.Split(_vm.Group, index, caret);
                _vm.Refresh();
                FocusRow(index + 1);
                e.Handled = true;
            }
            else if (plain && e.Key == Key.Back && caretOnly && box.CaretIndex == 0 && HasTextAt(index - 1))
            {
                e.Handled = true;
                _ = MergeAsync(index - 1, atJoin: true);
            }
            else if (plain && e.Key == Key.Delete && caretOnly && box.CaretIndex == text.Length && HasTextAt(index + 1))
            {
                e.Handled = true;
                _ = MergeAsync(index, atJoin: false);
            }
            else if (plain && (e.Key == Key.Up || e.Key == Key.Down))
            {
                // on the first / last line: on to the neighbouring box, skipping locked rows
                var layout = box.GetVisualDescendants().OfType<TextPresenter>().First().TextLayout;
                var line = layout.GetLineIndexFromCharacterIndex(box.CaretIndex, false);
                var step = e.Key == Key.Up ? -1 : 1;
                if (step < 0 ? line != 0 : line != layout.TextLines.Count - 1) return;
                var next = index + step;
                while (next >= 0 && next < _vm.Rows.Count && !_vm.Rows[next].HasText) next += step;
                if (next < 0 || next >= _vm.Rows.Count) return;
                FocusRow(next, step < 0 ? _vm.Rows[next].Draft.Length : 0);
                e.Handled = true;
            }
            else if (ctrl && (e.Key == Key.Z || e.Key == Key.Y) && !row.IsDirty)
            {
                // nothing unwritten: the window's history. With unwritten typing the box keeps its own undo.
                var redo = e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                var stack = GroupSlideEdits.UndoStackOf(_vm.Group)!;
                if (redo) stack.Redo();
                else stack.Undo();
                e.Handled = true;
            }
        }

        private bool HasTextAt(int index) => index >= 0 && index < _vm!.Rows.Count && _vm.Rows[index].HasText;

        private async Task MergeAsync(int upper, bool atJoin)
        {
            if (_vm == null) return;
            try
            {
                var items = _vm.Group.Items;
                _vm.CommitAll();
                var a = (MediaGroupItem.SlideItem)items[upper];
                var b = (MediaGroupItem.SlideItem)items[upper + 1];
                var warning = SlideReflow.MergeWarning(_vm.Group, upper);
                if (warning != null && !await ConfirmMerge(warning))
                {
                    // back where the key was pressed: the prompt took the focus
                    if (atJoin) FocusRow(upper + 1);
                    else FocusRow(upper, SlideReflow.Normalize(SlideReflow.MainBox(a)!.Text).Length);
                    return;
                }

                // the block may have changed while the prompt was up
                if (items.IndexOf(a) != upper || items.IndexOf(b) != upper + 1) return;

                var above = SlideReflow.Normalize(SlideReflow.MainBox(a)!.Text).Length;
                var join = SlideReflow.Merge(_vm.Group, upper);
                _vm.Refresh();
                FocusRow(upper, atJoin ? join : above);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not merge slides");
            }
        }

        private async Task<bool> ShowMergeConfirmation(string message)
        {
            if (TopLevel.GetTopLevel(this) is not Window owner) return false;
            var prompt = new MergeConfirmationWindow(message);
            await prompt.ShowDialog(owner);
            return prompt.Confirmed;
        }

        /// <summary>
        /// Runs a row button's action, after writing what is typed. The buttons take no focus, so a box may still hold
        /// typing. <paramref name="action"/> gets the row and its index.
        /// </summary>
        private void OnRow(object? sender, Action<ReflowRow, int> action)
        {
            if (_vm == null || (sender as Control)?.DataContext is not ReflowRow row) return;
            _vm.CommitAll();
            var index = _vm.IndexOf(row);
            if (index < 0) return;
            action(row, index);
        }

        private void ToggleHidden_OnClick(object? sender, RoutedEventArgs e) => OnRow(sender, (row, i) =>
        {
            // rebuild the editing instance's slides: after a move made with regenerate: false they are out of order,
            // and the flag would be mirrored onto the wrong (shared) slide
            GroupSlideEdits.SetHidden(_vm!.Group, new[] { i }, !row.IsHidden, regenerate: true);
            _vm.Refresh();
            FocusRow(i);
        });

        private void Delete_OnClick(object? sender, RoutedEventArgs e) => OnRow(sender, (_, i) =>
        {
            GroupSlideEdits.RemoveAt(_vm!.Group, i, "Delete Slide", regenerate: false);
            _vm.Refresh();
            FocusRow(Math.Min(i, _vm.Rows.Count - 1));
        });

        private void AddBelow_OnClick(object? sender, RoutedEventArgs e) => OnRow(sender, (_, i) =>
        {
            SlideReflow.AddBlankBelow(_vm!.Group, i);
            _vm.Refresh();
            FocusRow(i + 1);
        });

        private void MoveUp_OnClick(object? sender, RoutedEventArgs e) => OnRow(sender, (_, i) => Move(i, i - 1));

        private void MoveDown_OnClick(object? sender, RoutedEventArgs e) => OnRow(sender, (_, i) => Move(i, i + 1));

        private void Move(int from, int to)
        {
            if (to < 0 || to >= _vm!.Rows.Count) return;
            GroupSlideEdits.Move(_vm.Group, from, to, "Move Slide", regenerate: false);
            _vm.Refresh();
            FocusRow(to);
        }

        private void AddText_OnClick(object? sender, RoutedEventArgs e) => OnRow(sender, (_, i) =>
        {
            SlideReflow.AddTextBox(_vm!.Group, i);
            _vm.Refresh();
            FocusRow(i);
        });

        private void Fit_OnClick(object? sender, RoutedEventArgs e)
        {
            if (_vm == null) return;
            _vm.CommitAll();
            var at = CurrentIndex;
            Report(ReflowFit.FitAll(_vm.Group));
            if (at >= 0) FocusRow(Math.Min(at, _vm.Rows.Count - 1), int.MaxValue);
        }

        private void SplitToFit_OnClick(object? sender, RoutedEventArgs e) => OnRow(sender, (_, i) =>
        {
            Report(ReflowFit.SplitToFit(_vm!.Group, i));
            // at the end: at the start, a Backspace would merge the row upward
            FocusRow(i, int.MaxValue);
        });

        private void Report(int changed)
        {
            _vm!.Refresh();
            _vm.Status = changed switch
            {
                0 when _vm.Rows.Any(r => r.HasWarning) => "Some text still doesn't fit",
                0 => "Everything already fits",
                1 => "Changed 1 slide",
                _ => $"Changed {changed} slides",
            };
        }

        private void AddSlide_OnClick(object? sender, RoutedEventArgs e)
        {
            if (_vm == null) return;
            SlideReflow.AddSlide(_vm.Group);
            _vm.Refresh();
            FocusRow(_vm.Rows.Count - 1);
        }

        private void Box_OnLostFocus(object? sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is ReflowRow row) _vm?.Commit(row);
        }

        private void Thumbnail_OnDoubleTapped(object? sender, TappedEventArgs e)
        {
            if (_vm == null || RowOf(sender) is not { } row) return;
            var index = _vm.IndexOf(row);
            if (index >= 0) OpenSlide?.Invoke(index);
        }
    }
}
