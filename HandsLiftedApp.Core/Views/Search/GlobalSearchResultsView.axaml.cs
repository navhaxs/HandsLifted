using System;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using HandsLiftedApp.Core.Models.Library;
using Material.Icons;

namespace HandsLiftedApp.Core.Views.Search
{
    /// <summary>
    /// The result list for a <c>GlobalSearchViewModel</c>. Choosing a row (Add button, double-click or Enter)
    /// raises <see cref="ResultChosen"/>; the host decides what that does.
    /// </summary>
    public partial class GlobalSearchResultsView : UserControl
    {
        public event EventHandler<GlobalSearchResult>? ResultChosen;

        public GlobalSearchResultsView()
        {
            InitializeComponent();
            // Tunnels: ListBox handles Enter itself (to select), which would hide it from a bubbling handler.
            ResultList.AddHandler(KeyDownEvent, ResultList_OnKeyDown, RoutingStrategies.Tunnel);
        }

        /// <summary>Moves keyboard focus into the list (Down arrow from a search box).</summary>
        public void FocusFirstResult()
        {
            if (ResultList.ItemCount == 0) return;
            ResultList.SelectedIndex = 0;
            ResultList.ScrollIntoView(0);
            ResultList.ContainerFromIndex(0)?.Focus(NavigationMethod.Directional);
        }

        private void AddButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Control { DataContext: GlobalSearchResult result }) ResultChosen?.Invoke(this, result);
        }

        private void ResultList_OnDoubleTapped(object? sender, TappedEventArgs e)
        {
            // Only a row counts: not the scroll bar, and not the Add button (which has already chosen).
            var source = e.Source as Control;
            if (source?.FindAncestorOfType<Button>(includeSelf: true) != null) return;
            if (source?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is GlobalSearchResult result)
                ResultChosen?.Invoke(this, result);
        }

        private void ResultList_OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || ResultList.SelectedItem is not GlobalSearchResult result) return;
            e.Handled = true;
            ResultChosen?.Invoke(this, result);
        }
    }

    public sealed class GlobalResultKindToIconConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
        {
            GlobalResultKind.Song => MaterialIconKind.Music,
            GlobalResultKind.SlideBlock => MaterialIconKind.CardMultiple,
            GlobalResultKind.Image => MaterialIconKind.Image,
            GlobalResultKind.Video => MaterialIconKind.Video,
            GlobalResultKind.Pdf => MaterialIconKind.FilePdfBox,
            GlobalResultKind.PowerPoint => MaterialIconKind.FilePowerpoint,
            _ => MaterialIconKind.File
        };

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
