using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using HandsLiftedApp.Behaviours;
using HandsLiftedApp.Controls;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Services;
using HandsLiftedApp.Controls.Messages;
using HandsLiftedApp.Models.PlaylistActions;
using HandsLiftedApp.Models.UI;
using ReactiveUI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Reflection;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Avalonia.Threading;
using HandsLiftedApp.Data.Models.Items;

namespace HandsLiftedApp.Core.Controls.Navigation
{
    // TODO disable spyscroll feature as its rather buggy
    // good effort tho.
    public partial class PlaylistOutlineView : UserControl
    {
        private static readonly object syncSlidesLock = new object();

        ListBox listBox;

        public PlaylistOutlineView()
        {
            InitializeComponent();

            if (Design.IsDesignMode)
            {
                return;
            }

            this.WhenAnyValue(x => x.Bounds)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe(bounds =>
                {
                    Root.IsVisible = bounds.Width >= 70;
                });

            listBox = this.FindControl<ListBox>("itemsListBox");
            listBox.SelectionChanged += ListBox_SelectionChanged;
            // Avalonia's ListBox selects the item under the pointer on a right-click too (so the
            // context menu acts on the right item). We don't want that to navigate/flash the
            // main view. Catch the button in the Tunnel phase, which runs before the selection
            // change this press causes, so we can tell SelectionChanged to ignore it.
            listBox.AddHandler(PointerPressedEvent, ListBox_PointerPressedPreview, RoutingStrategies.Tunnel);

            MessageBus.Current.Listen<SpyScrollUpdateMessage>()
                .Subscribe(x =>
                {
                    lock (syncSlidesLock)
                    {
                        listBox.SelectionChanged -= ListBox_SelectionChanged;
                        listBox.SelectedIndex = x.Index;
                        listBox.SelectionChanged += ListBox_SelectionChanged;
                    }
                });

            SetupDnd("Files",
                d => d.Add(DataTransferItem.Create(DataFormat.Text,
                    Assembly.GetEntryAssembly()?.GetModules().FirstOrDefault()?.FullyQualifiedName ?? string.Empty)),
                DragDropEffects.Copy);
        }

        // the row showing a design overlay
        private Control? _designTarget;

        private void ClearDesignOverlay()
        {
            if (_designTarget != null) DesignDropOverlay.Clear(_designTarget);
            _designTarget = null;
        }

        // A DragLeave followed at once by a DragEnter/DragOver is only the pointer crossing between children.
        private bool _dragLeft;

        private static void ReportHover(int? slot, bool isItem = false) =>
            MessageBus.Current.SendMessage(new DragHoverSlotMessage { Slot = slot, IsItem = isItem });

        // A dragged design goes onto the item whose row is under the pointer. It never inserts anything.
        private void HandleDesignDrag(DragEventArgs e, DesignDragData dragged, bool drop)
        {
            e.Handled = true;
            var playlist = Globals.Instance.MainViewModel.Playlist;
            var row = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
            var theme = playlist.Designs.FirstOrDefault(t => t.Id == dragged.ThemeId);
            var item = row?.DataContext as Item;
            var plan = theme != null && item != null ? DesignDrop.Plan(theme, item) : null;

            if (drop || plan == null || row != _designTarget) ClearDesignOverlay();

            if (plan == null)
            {
                ReportHover(null);
                e.DragEffects = DragDropEffects.None;
                return;
            }

            e.DragEffects &= DragDropEffects.Copy;
            if (drop)
            {
                ReportHover(null);
                DesignDropApply.Execute(playlist, item!, theme!, plan);
                return;
            }

            ReportHover(listBox.IndexFromContainer(row!), isItem: true);

            _designTarget = row;
            DesignDropOverlay.Show(row!, plan.Text);
        }

        private bool _ignoreNextSelection;

        private void ListBox_PointerPressedPreview(object? sender, PointerPressedEventArgs e)
        {
            var props = e.GetCurrentPoint(listBox).Properties;
            _ignoreNextSelection = props.IsRightButtonPressed;

            // Clicking the already-selected item causes no SelectionChanged, so flash explicitly.
            if (props.IsLeftButtonPressed
                && (e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>() is { } container)
            {
                var index = listBox.IndexFromContainer(container);
                if (index > -1 && index == listBox.SelectedIndex)
                    MessageBus.Current.SendMessage(new NavigateToItemMessage() { Index = index, Flash = true });
            }
        }

        private void ListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            var ignore = _ignoreNextSelection;
            _ignoreNextSelection = false;

            if (ignore)
                return;

            if (listBox.SelectedIndex > -1)
                MessageBus.Current.SendMessage(new NavigateToItemMessage() { Index = listBox.SelectedIndex, Flash = true });
        }

        // private Control lastHoveredListItem;
        int lastHoveredIndex = -1;
        private bool drawBottomEdge;
        Control lastAdornerElement;

        void SetupDnd(string suffix, Action<DataTransfer> factory, DragDropEffects effects)
        {
            void Calculate(object? sender, DragEventArgs e)
            {
                var containers = listBox.GetRealizedContainers();
                if (containers.Count() == 0)
                {
                    lastHoveredIndex = -1;
                    return;
                }
                // containers' Bounds are relative to the items panel, which moves when the outline is scrolled
                var panelPoint = e.GetPosition(listBox.ItemsPanelRoot);
                var found = listBox.GetRealizedContainers().LastOrDefault(
                    (Func<Control, bool>)(container =>
                    {
                        return panelPoint.Y >= container.Bounds.Top && panelPoint.Y <= container.Bounds.Bottom;
                    }), listBox.GetRealizedContainers().Last());
                int foundIndex = listBox.IndexFromContainer(found);

                var relativePoint = e.GetPosition(found);
                var isUpper = relativePoint.Y < found.Bounds.Height / 2;

                int calculatedTargetIndex = isUpper ? foundIndex : foundIndex + 1;
                if (lastHoveredIndex != calculatedTargetIndex)
                {
                    clearLastAdornerLayer();
                }

                lastHoveredIndex = calculatedTargetIndex;
                (lastAdornerElement, drawBottomEdge) = InsertIndicator.Resolve(listBox, found, isUpper);
            }

            void DragOver(object? sender, DragEventArgs e)
            {
                _dragLeft = false;
                if (e.DataTransfer.TryGetValue(DesignDragData.Format) is { } design)
                {
                    HandleDesignDrag(e, design, drop: false);
                    return;
                }

                if (e.Source is Control c && c.Name == "MoveTarget")
                {
                    e.DragEffects = e.DragEffects & (DragDropEffects.Move);
                }
                else
                {
                    e.DragEffects = e.DragEffects & (DragDropEffects.Copy);
                }

                // A dragged slide becomes a new group at the gap: refused (no indicator) if it can't leave its group.
                if (e.DataTransfer.TryGetValue(SlideDragDropCustomDataFormat.Format) is { } slide)
                {
                    if (!SlideMoveService.CanExtract(Globals.Instance.MainViewModel.Playlist, slide.SourceItemUUID))
                    {
                        e.DragEffects = DragDropEffects.None;
                        clearLastAdornerLayer();
                        ReportHover(null);
                        return;
                    }
                }
                // Otherwise only allow if the dragged data contains text or filenames.
                else if (!e.DataTransfer.Contains(DataFormat.Text)
                    && !e.DataTransfer.Contains(DataFormat.File)) {
                    //&& !e.Data.Contains(CustomFormat))
                    e.DragEffects = DragDropEffects.None;
                }

                Calculate(sender, e);
                ReportHover(e.DragEffects == DragDropEffects.None || lastHoveredIndex < 0 ? null : lastHoveredIndex);

                if (lastAdornerElement == null)
                {
                    return;
                }

                // DragOver fires continuously: replace the indicator instead of stacking a new one per event.
                AdornerLayer.GetAdornerLayer(lastAdornerElement)?.Children.Clear();
                InsertIndicator.Show(lastAdornerElement, drawBottomEdge);
            }

            // Avalonia raises this, not DragOver, as the pointer reaches another control
            void DragEnter(object? sender, DragEventArgs e)
            {
                _dragLeft = false;
                if (e.DataTransfer.TryGetValue(DesignDragData.Format) is { } design)
                    HandleDesignDrag(e, design, drop: false);
            }

            void Drop(object? sender, DragEventArgs e)
            {
                if (e.DataTransfer.TryGetValue(DesignDragData.Format) is { } design)
                {
                    HandleDesignDrag(e, design, drop: true);
                    return;
                }

                if (e.Source is Control c && c.Name == "MoveTarget")
                {
                    e.DragEffects = e.DragEffects & (DragDropEffects.Move);
                }
                else
                {
                    e.DragEffects = e.DragEffects & (DragDropEffects.Copy);
                }

                Calculate(sender, e);
                ReportHover(null);
                
                if (e.DataTransfer.Contains(DataFormat.File))
                {
                    var paths = e.DataTransfer.TryGetFiles()?.Select(f => f.Path.LocalPath).ToList() ?? new List<string>();
                    MessageBus.Current.SendMessage(new AddItemByFilePathMessage(paths, lastHoveredIndex != -1 ? lastHoveredIndex : null));
                }

                clearLastAdornerLayer();

                if (e.DataTransfer.TryGetValue(SlideDragDropCustomDataFormat.Format) is { } slide)
                {
                    MessageBus.Current.SendMessage(new MoveSlideCommand()
                    {
                        SourceItemUUID = slide.SourceItemUUID,
                        SourceSlideIndex = slide.SourceSlideIndex,
                        SourceSlideIndices = slide.SourceSlideIndices,
                        DestItemInsertIndex = lastHoveredIndex != -1
                            ? lastHoveredIndex
                            : Globals.Instance.MainViewModel.Playlist.Items.Count
                    });
                }
            }

            void DragLeave(object? sender, DragEventArgs e)
            {
                ClearDesignOverlay();

                _dragLeft = true;
                Dispatcher.UIThread.Post(() =>
                {
                    if (_dragLeft) ReportHover(null);
                });

                if (e.DataTransfer.Contains(DesignDragData.Format))
                {
                    e.Handled = true;
                    return;
                }

                clearLastAdornerLayer();
            }

            void clearLastAdornerLayer()
            {
                if (lastAdornerElement != null)
                {
                    var adornerLayer = AdornerLayer.GetAdornerLayer(lastAdornerElement);
                    adornerLayer?.Children.Clear();
                    lastAdornerElement = null;
                }
            }
            AddHandler(DragDrop.DropEvent, Drop);
            AddHandler(DragDrop.DragOverEvent, DragOver);
            AddHandler(DragDrop.DragEnterEvent, DragEnter);
            AddHandler(DragDrop.DragLeaveEvent, DragLeave);
        }

        private void MoveUpItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Control control)
            {
                MessageBus.Current.SendMessage(new MoveItemCommand()
                    { SourceItem = (Item)control.DataContext, Direction = MoveItemCommand.DirectionValue.UP });
            }
        }

        private void MoveDownItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Control control)
            {
                MessageBus.Current.SendMessage(new MoveItemCommand()
                    { SourceItem = (Item)control.DataContext, Direction = MoveItemCommand.DirectionValue.DOWN });
            }
        }

        private void DuplicateItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Control control)
            {
                MessageBus.Current.SendMessage(new MoveItemCommand()
                    { SourceItem = (Item)control.DataContext, Direction = MoveItemCommand.DirectionValue.DUPLICATE });
            }
        }

        private void DeleteItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Control control)
            {
                // TODO confirmation window

                MessageBus.Current.SendMessage(new MoveItemCommand()
                    { SourceItem = (Item)control.DataContext, Direction = MoveItemCommand.DirectionValue.REMOVE });
            }
        }

        private void AddItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Control control)
            {
                int? insertIndex;
                if (control.DataContext is Item SourceItem)
                {
                    insertIndex = Globals.Instance.MainViewModel.Playlist.Items.IndexOf(SourceItem) + 1;
                }
                else
                {
                    insertIndex = Globals.Instance.MainViewModel.Playlist.Items.Count;
                }

                HandleAddItemButtonClick.ShowAddWindow(insertIndex, sender);
            }
        }

        private void AddContentButton_OnClick(object? sender, RoutedEventArgs e)
        {
            // HandleAddItemButtonClick.ShowAddWindow(null, sender);
        }

        object __lockObj = new();
        private List<StyledElement> _attachedListBoxItems = new();

        private void StyledElement_OnAttachedToLogicalTree(object? sender, LogicalTreeAttachmentEventArgs e)
        {
            clearMenuOpenClasses();

            if (sender is Control control)
            {
                var listBoxItem = control?.Parent?.Parent;
                if (listBoxItem is not null)
                {
                    lock (__lockObj)
                    {
                        _attachedListBoxItems.Add(listBoxItem);
                        listBoxItem.Classes.Add("menu-open");
                    }
                }
            }
        }

        private void MenuBase_OnClosed(object? sender, RoutedEventArgs e)
        {
            clearMenuOpenClasses();
        }

        private void clearMenuOpenClasses()
        {
            lock (__lockObj)
            {
                foreach (var listBoxItem in _attachedListBoxItems)
                {
                    listBoxItem.Classes.Remove("menu-open");
                }
                _attachedListBoxItems.Clear();
            }
        }
    }
}