using System;
using System.Collections.Generic;
using System.IO;
using System.Reactive;
using System.Reactive.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using HandsLiftedApp.Controls.Messages;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.ViewModels.AddItem;
using HandsLiftedApp.Core.ViewModels.AddItem.Pages;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Importer.GoogleSlides;
using HandsLiftedApp.Models.PlaylistActions;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.Views.AddItem.Pages
{
    public partial class StartView : UserControl
    {
        public StartView()
        {
            InitializeComponent();
            SearchBoxControl.AddHandler(KeyDownEvent, SearchBox_OnPreviewKeyDown, RoutingStrategies.Tunnel);

            // GotFocus += delegate { SearchBox.Focus(); };
        }

        private void ImportFileButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is StartViewModel vm)
            {
                RunImport(vm.AddItemViewModel);
            }
        }

        private void CreateSlideButton_OnClick(object? sender, RoutedEventArgs e)
        {
            SlideEditorWindow w = new();
            w.Show();
        }

        private async void RunImport(AddItemViewModel vm)
        {
            var filePaths = await vm.ShowOpenFileDialog.Handle(Unit.Default); // TODO pass accepted file types list
            if (filePaths != null && filePaths.Length > 0)
            {
                MessageBus.Current.SendMessage(new AddItemByFilePathMessage(new List<string>(filePaths), vm.ItemInsertIndex));
                CloseWindow();
            }
        }

        private void MusicButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Control control)
            {
                if (DataContext is AddItemPageViewModel vm)
                {
                    vm.AddItemViewModel.Page =
                        new ResultsViewModel(vm.AddItemViewModel, control.DataContext as Library);
                }
            }
        }

        private void CreateItemButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Button button)
            {
                // Item? nearestItem = null;
                // int? itemInsertIndex = null;
                //
                // var parentAddItemButton = ControlExtension.FindAncestor<AddItemButton>(menuItem);
                //
                var itemInsertIndex = Globals.Instance.MainViewModel.Playlist.ActiveItemInsertIndex;
                AddItemMessage.AddItemType type;
                Enum.TryParse(button.CommandParameter.ToString(), out type);
                MessageBus.Current.SendMessage(new AddItemMessage { Type = type, InsertIndex = itemInsertIndex });

                Globals.Instance.MainViewModel.Playlist.ActiveItemInsertIndex = null;

                switch (button.CommandParameter)
                {
                    case "Logo":
                        break;
                    default:
                        break;
                }

                CloseWindow();
            }
        }

        // Tunnels so it runs before the TextBox, and before the dialog's cancel button sees Escape.
        private void SearchBox_OnPreviewKeyDown(object? sender, KeyEventArgs e)
        {
            if (DataContext is not StartViewModel vm || !vm.Search.HasQuery) return;

            if (e.Key == Key.Escape)
            {
                vm.Search.SearchTerm = "";
                e.Handled = true;
            }
            else if (e.Key == Key.Down)
            {
                SearchResults.FocusFirstResult();
                e.Handled = true;
            }
        }

        private void SearchResults_OnResultChosen(object? sender, GlobalSearchResult result)
        {
            if (DataContext is not StartViewModel vm) return;

            // Listed from memory: the file may have gone since.
            if (!File.Exists(result.FullPath))
            {
                vm.Search.Forget(result);
                return;
            }

            MessageBus.Current.SendMessage(new AddItemByFilePathMessage(
                new List<string> { result.FullPath }, vm.AddItemViewModel.ItemInsertIndex));
            CloseWindow();
        }

        private void CloseWindow()
        {
            var t = TopLevel.GetTopLevel(this);
            if (t is Window parentWindow)
            {
                parentWindow.Close();
            }
        }

        private async void ButtonImportGoogleSlides_OnClick(object? sender, RoutedEventArgs e)
        {
            Window? window = FindOwnerWindow();
            if (window == null) return;

            var GoogleSlidesPresentationId = await ImportWizard.Run(window);

            if (GoogleSlidesPresentationId == null)
            {
                // abort
                return;
            }

            var itemInsertIndex = Globals.Instance.MainViewModel.Playlist.ActiveItemInsertIndex;
            MessageBus.Current.SendMessage(new AddItemMessage() {InsertIndex = itemInsertIndex, Type = AddItemMessage.AddItemType.GoogleSlides, CreateInfo = GoogleSlidesPresentationId});
            CloseWindow();
        }

        private async void ButtonImportOnlineVideo_OnClick(object? sender, RoutedEventArgs e)
        {
            Window? window = FindOwnerWindow();
            if (window == null) return;

            var dialog = new OnlineVideoUrlDialog();
            await dialog.ShowDialog(window);

            if (dialog.Result == null)
            {
                // abort
                return;
            }

            var itemInsertIndex = Globals.Instance.MainViewModel.Playlist.ActiveItemInsertIndex;
            MessageBus.Current.SendMessage(new AddItemMessage() {InsertIndex = itemInsertIndex, Type = AddItemMessage.AddItemType.OnlineVideo, CreateInfo = dialog.Result});
            CloseWindow();
        }

        // this.VisualRoot / TopLevel.GetTopLevel(this) have been observed returning null here even
        // though StartView is hosted directly inside AddItemWindow (see logs/visionscreens_app_log.txt
        // 00:15:43 fatal ArgumentNullException from ButtonImportGoogleSlides_OnClick). Walk the logical
        // tree instead, matching AddItemFlyoutResourceDictionary.OnMenuItemClick's Scripture case.
        private Window? FindOwnerWindow()
        {
            Control? ancestor = this;
            while (ancestor != null)
            {
                if (ancestor is Window w) return w;
                ancestor = ancestor.Parent as Control;
            }

            return null;
        }

        private async void ButtonCreateFreeTextSlide_OnClick(object? sender, RoutedEventArgs e)
        {
            var itemInsertIndex = Globals.Instance.MainViewModel.Playlist.ActiveItemInsertIndex;
            MessageBus.Current.SendMessage(new AddItemMessage() {InsertIndex = itemInsertIndex, Type = AddItemMessage.AddItemType.BlankGroup});
            CloseWindow();
        }
    }
}