using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using HandsLiftedApp.Controls.Messages;
using HandsLiftedApp.Data.Models.Items;
using Material.Icons;
using Material.Icons.Avalonia;
using ReactiveUI;

namespace HandsLiftedApp.Core.Views
{
    /// <summary>
    /// The right-click menu of a playlist item header (Move Up/Down, Duplicate, Replace, Remove).
    /// Shared by the item card (<see cref="HandsLiftedApp.Controls.ItemSlidesView"/>) and the pinned header, so both
    /// act on their DataContext item the same way.
    /// </summary>
    public sealed class ItemContextMenu : ContextMenu
    {
        // a C# subclass otherwise looks up a theme for its own type and opens as an empty popup
        protected override Type StyleKeyOverride => typeof(ContextMenu);

        public ItemContextMenu()
        {
            Items.Add(Entry("Move Up", MaterialIconKind.ArrowUp,
                (s, _) => Send(s, MoveItemCommand.DirectionValue.UP)));
            Items.Add(Entry("Move Down", MaterialIconKind.ArrowDown,
                (s, _) => Send(s, MoveItemCommand.DirectionValue.DOWN)));
            Items.Add(Entry("Duplicate Item", MaterialIconKind.ContentDuplicate,
                (s, _) => Send(s, MoveItemCommand.DirectionValue.DUPLICATE)));
            Items.Add(new Separator());
            Items.Add(Entry("Replace Item", MaterialIconKind.SwapHorizontal, null));
            Items.Add(Entry("Remove Item", MaterialIconKind.Times,
                (s, _) => Send(s, MoveItemCommand.DirectionValue.REMOVE)));
        }

        private static MenuItem Entry(string header, MaterialIconKind icon, EventHandler<RoutedEventArgs>? click)
        {
            var item = new MenuItem { Header = header, Icon = new MaterialIcon { Kind = icon } };
            if (click != null)
                item.Click += click;
            return item;
        }

        private static void Send(object? sender, MoveItemCommand.DirectionValue direction)
        {
            if (sender is Control { DataContext: Item item })
                MessageBus.Current.SendMessage(new MoveItemCommand { SourceItem = item, Direction = direction });
        }
    }
}
