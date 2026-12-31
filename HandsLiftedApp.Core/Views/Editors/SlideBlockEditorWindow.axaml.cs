using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Views.Editors
{
    /// <summary>
    /// Edits one library slide block. The block is shared: every edit is written to the library file (by
    /// <c>SlideBlockIndex</c>) and shows up in every playlist that references it. History is this window's own.
    /// </summary>
    public partial class SlideBlockEditorWindow : Window
    {
        private static readonly Dictionary<Guid, SlideBlockEditorWindow> Open_ = new();

        public SlideBlockEditorWindow()
        {
            InitializeComponent();
            Closed += (_, _) =>
            {
                if (DataContext is SlideBlockEditorViewModel vm)
                {
                    if (Open_.TryGetValue(vm.Block.UUID, out var w) && ReferenceEquals(w, this))
                        Open_.Remove(vm.Block.UUID);
                    vm.Dispose();
                }
            };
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

        private void UndoButton_OnClick(object? sender, RoutedEventArgs e) =>
            (DataContext as SlideBlockEditorViewModel)?.UndoStack.Undo();

        private void RedoButton_OnClick(object? sender, RoutedEventArgs e) =>
            (DataContext as SlideBlockEditorViewModel)?.UndoStack.Redo();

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

            if (e.Key == Key.Z && !shift) vm.UndoStack.Undo();
            else if (e.Key == Key.Y || (e.Key == Key.Z && shift)) vm.UndoStack.Redo();
            else return;

            e.Handled = true;
        }
    }
}
