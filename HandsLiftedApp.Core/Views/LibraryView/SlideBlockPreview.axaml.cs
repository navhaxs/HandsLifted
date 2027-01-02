using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Views.Editors;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Models.PlaylistActions;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.Views.LibraryView
{
    /// <summary>The right-hand pane of a slide block library: the block's slides, Edit and Add to playlist.</summary>
    public partial class SlideBlockPreview : UserControl
    {
        public static readonly StyledProperty<LibraryItem?> LibraryItemProperty =
            AvaloniaProperty.Register<SlideBlockPreview, LibraryItem?>(nameof(LibraryItem));

        public LibraryItem? LibraryItem
        {
            get => GetValue(LibraryItemProperty);
            set => SetValue(LibraryItemProperty, value);
        }

        public static readonly StyledProperty<SlideBlockItem?> BlockProperty =
            AvaloniaProperty.Register<SlideBlockPreview, SlideBlockItem?>(nameof(Block));

        public SlideBlockItem? Block
        {
            get => GetValue(BlockProperty);
            set => SetValue(BlockProperty, value);
        }

        public SlideBlockPreview()
        {
            InitializeComponent();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            // the library also opens from windows that have no playlist to add to
            var hasMainWindow = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
                ?.Windows.OfType<MainWindow>().Any() ?? false;
            AddToPlaylistButton.IsVisible = hasMainWindow;
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == BlockProperty || change.Property == LibraryItemProperty)
            {
                var enabled = Block != null && LibraryItem != null;
                EditButton.IsEnabled = enabled;
                AddToPlaylistButton.IsEnabled = enabled;
            }
        }

        private void AddToPlaylistButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (LibraryItem == null) return;
            MessageBus.Current.SendMessage(new AddItemByFilePathMessage(
                new List<string> { LibraryItem.FullFilePath }, null)); // null = append to end
        }

        private void EditButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (Block != null) SlideBlockEditorWindow.Open(Block);
        }
    }
}
