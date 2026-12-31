using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.ViewModels.Editor;
using HandsLiftedApp.Core.Views.Confirmation;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Data.Models.Items;
using Serilog;

namespace HandsLiftedApp.Core.Views.LibraryView
{
    public partial class LibraryQueryView : UserControl
    {
        private const double DragThreshold = 4.0;
        private Point? _dragStart;
        private LibraryItem? _pendingDragItem;
        private Control? _pendingDragControl;
        private PointerPressedEventArgs? _pendingDragPressedArgs;

        public LibraryQueryView()
        {
            InitializeComponent();
        }

        private void DockPanel_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (sender is Control control && control.DataContext is LibraryItem libraryItem)
            {
                _dragStart = e.GetPosition(null);
                _pendingDragItem = libraryItem;
                _pendingDragControl = control;
                _pendingDragPressedArgs = e;
                control.PointerMoved += DockPanel_PointerMoved;
                control.PointerReleased += DockPanel_PointerReleased;
                e.Pointer.Capture(control);
            }
        }

        private void DockPanel_PointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            CancelPendingDrag();
        }

        private void CancelPendingDrag()
        {
            if (_pendingDragControl != null)
            {
                _pendingDragControl.PointerMoved -= DockPanel_PointerMoved;
                _pendingDragControl.PointerReleased -= DockPanel_PointerReleased;
            }
            _dragStart = null;
            _pendingDragItem = null;
            _pendingDragControl = null;
            _pendingDragPressedArgs = null;
        }

        private async void DockPanel_PointerMoved(object? sender, PointerEventArgs e)
        {
            if (_dragStart == null || _pendingDragItem == null || _pendingDragPressedArgs == null) return;

            var delta = e.GetPosition(null) - _dragStart.Value;
            if (Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold) return;

            var item = _pendingDragItem;
            var pressedArgs = _pendingDragPressedArgs;
            CancelPendingDrag();

            var dragData = new DataTransfer();
            var topLevel = TopLevel.GetTopLevel(this);
            IStorageFile file = await topLevel.StorageProvider.TryGetFileFromPathAsync(new Uri(item.FullFilePath));
            dragData.Add(DataTransferItem.Create(DataFormat.File, file));

            await DragDrop.DoDragDropAsync(pressedArgs, dragData, DragDropEffects.Copy);
        }

        private void InputElement_OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                SearchBox.Text = "";
            }
        }
        
        private async void AddItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not LibraryQueryViewModel vm) return;

            if (vm.IsSlideBlockLibrary)
            {
                await NewSlideBlockAsync(vm.ActiveSlideBlockLibrary!);
                return;
            }

            var songLibrary = vm.ActiveSongLibrary;
            if (songLibrary == null) return;

            var playlist = Globals.Instance.MainViewModel.Playlist;
            var editorVm = new SongEditorViewModel(SongItemInstance.NewDraft(playlist), playlist)
            {
                SongLibrary = songLibrary
            };
            var editor = new SongEditorWindow { DataContext = editorVm };
            editor.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            editor.Show();
        }

        /// <summary>Asks for a title, writes a new empty block into the library and opens it in the editor.</summary>
        private async System.Threading.Tasks.Task NewSlideBlockAsync(SlideBlockLibrary library)
        {
            var title = "New slide block";
            if (TopLevel.GetTopLevel(this) is Window parent)
            {
                var dialog = new RenameDialog(title, "Name the new slide block", "Create");
                await dialog.ShowDialog(parent);
                if (dialog.ResultName == null) return;
                title = dialog.ResultName;
            }

            var block = new SlideBlockItem { Title = title };
            try
            {
                library.CreateFile(block);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to create slide block {Title} in {Directory}", title, library.Config.Directory);
                return;
            }

            SlideBlockEditorWindow.Open(block);
        }

        private void LibraryList_OnDoubleTapped(object? sender, TappedEventArgs e)
        {
            if (DataContext is not LibraryQueryViewModel { IsSlideBlockLibrary: true } vm) return;
            if (GetClickedItem(e.Source) is not { } item) return;
            if (vm.ActiveSlideBlockLibrary!.Resolve(item) is { } block) SlideBlockEditorWindow.Open(block);
        }

        private SongLibrary? GetSongLibrary() =>
            (DataContext as LibraryQueryViewModel)?.ActiveSongLibrary;

        /// <summary>Whichever library (songs or slide blocks) this list shows.</summary>
        private Library? GetActiveLibrary() =>
            (DataContext as LibraryQueryViewModel) is { } vm
                ? (Library?)vm.ActiveSongLibrary ?? vm.ActiveSlideBlockLibrary
                : null;

        private static LibraryItem? GetClickedItem(object? sender)
        {
            // walk up from the clicked visual to the row that carries the LibraryItem
            for (var node = sender as StyledElement; node != null; node = node.Parent)
                if (node is Control { DataContext: LibraryItem item }) return item;
            return null;
        }

        private ContextMenu? _emptySpaceMenu;

        private void SongListBox_ContextRequested(object? sender, ContextRequestedEventArgs e)
        {
            if (e.Handled) return;

            // If source is inside a ListBoxItem, that item's ContextMenu handles it
            var source = e.Source as StyledElement;
            while (source != null && !ReferenceEquals(source, sender))
            {
                if (source is ListBoxItem) return;
                source = source.Parent;
            }

            if (_emptySpaceMenu == null)
            {
                var refresh = new MenuItem { Header = "Refresh Library" };
                refresh.Click += RefreshLibrary_OnClick;
                _emptySpaceMenu = new ContextMenu();
                _emptySpaceMenu.Items.Add(refresh);
            }
            _emptySpaceMenu.Open(sender as Control);
            e.Handled = true;
        }

        private void RefreshLibrary_OnClick(object? sender, RoutedEventArgs e)
        {
            GetActiveLibrary()?.TriggerRefresh();
        }

        private async void DeleteItem_OnClick(object? sender, RoutedEventArgs e)
        {
            var item = GetClickedItem(sender);
            if (item == null || !File.Exists(item.FullFilePath)) return;
            var parent = TopLevel.GetTopLevel(this) as Window;
            if (parent == null) return;

            var dialog = new DeleteConfirmationWindow(item.Title);
            await dialog.ShowDialog(parent);
            if (!dialog.Confirmed) return;

            try
            {
                File.Delete(item.FullFilePath);
                GetActiveLibrary()?.TriggerRefresh();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to delete library item {Path}", item.FullFilePath);
            }
        }

        private void DuplicateItem_OnClick(object? sender, RoutedEventArgs e)
        {
            var item = GetClickedItem(sender);
            if (item == null || !File.Exists(item.FullFilePath)) return;

            // A copied block file would carry the original's id, so both rows would edit one block: make a real copy.
            if (DataContext is LibraryQueryViewModel { IsSlideBlockLibrary: true } blockVm
                && blockVm.ActiveSlideBlockLibrary!.Resolve(item) is { } original)
            {
                try
                {
                    var copy = (SlideBlockItem)original.Clone();
                    copy.UUID = Guid.NewGuid();
                    copy.Title = original.Title + " (Copy)";
                    blockVm.ActiveSlideBlockLibrary.CreateFile(copy);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to duplicate slide block {Path}", item.FullFilePath);
                }

                return;
            }

            var dir = Path.GetDirectoryName(item.FullFilePath)!;
            var nameNoExt = Path.GetFileNameWithoutExtension(item.FullFilePath);
            var ext = Path.GetExtension(item.FullFilePath);
            var dest = Path.Combine(dir, nameNoExt + " (Copy)" + ext);
            int i = 2;
            while (File.Exists(dest))
                dest = Path.Combine(dir, $"{nameNoExt} (Copy {i++}){ext}");
            try
            {
                File.Copy(item.FullFilePath, dest);
                GetActiveLibrary()?.TriggerRefresh();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to duplicate library item {Path}", item.FullFilePath);
            }
        }

        private async void RenameItem_OnClick(object? sender, RoutedEventArgs e)
        {
            var item = GetClickedItem(sender);
            if (item == null || !File.Exists(item.FullFilePath)) return;
            var parent = TopLevel.GetTopLevel(this) as Window;
            if (parent == null) return;

            var dialog = new RenameDialog(LibraryItem.TitleFromPath(item.FullFilePath));
            await dialog.ShowDialog(parent);
            if (dialog.ResultName == null) return;

            if (DataContext is LibraryQueryViewModel { IsSlideBlockLibrary: true } blockVm)
            {
                try
                {
                    blockVm.ActiveSlideBlockLibrary!.Rename(item, dialog.ResultName);
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to rename slide block {Path} to {Name}", item.FullFilePath, dialog.ResultName);
                }

                return;
            }

            var dir = Path.GetDirectoryName(item.FullFilePath)!;
            var ext = Path.GetExtension(item.FullFilePath);
            var invalidChars = Path.GetInvalidFileNameChars();
            var safeName = string.Concat(dialog.ResultName.Select(c => invalidChars.Contains(c) ? '_' : c));
            var newPath = Path.Combine(dir, safeName + ext);
            if (newPath == item.FullFilePath) return;

            try
            {
                File.Move(item.FullFilePath, newPath);
                GetActiveLibrary()?.TriggerRefresh();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to rename library item {Path} → {NewPath}", item.FullFilePath, newPath);
            }
        }
    }
}