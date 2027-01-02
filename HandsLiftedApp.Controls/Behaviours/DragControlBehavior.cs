using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Xaml.Interactivity;
using HandsLiftedApp.Controls.Messages;
using HandsLiftedApp.Extensions;
using ReactiveUI;
using System;
using System.Linq;

namespace HandsLiftedApp.Behaviours
{
    /// <summary>
    /// A behavior that allows controls to be moved around the canvas using RenderTransform of <see cref="Behavior.AssociatedObject"/>.
    /// </summary>
    public sealed class DragControlBehavior : Behavior<Control>
    {
        /// <summary>
        /// Identifies the <seealso cref="TargetControl"/> avalonia property.
        /// </summary>
        public static readonly StyledProperty<Control?> TargetControlProperty =
            AvaloniaProperty.Register<DragControlBehavior, Control?>(nameof(TargetControl));

        private Control? _parent;
        private TopLevel? _topLevel;
        private Point _previous;
        private bool isDragging = false;
        private DateTime? _whenPointerPressed;
        private double DEADZONE = 8;

        /// <summary>
        /// Gets or sets the target control to be moved around instead of <see cref="IBehavior.AssociatedObject"/>. This is a avalonia property.
        /// </summary>
        [ResolveByName]
        public Control? TargetControl
        {
            get => GetValue(TargetControlProperty);
            set => SetValue(TargetControlProperty, value);
        }

        /// <inheritdoc />
        protected override void OnAttachedToVisualTree()
        {
            base.OnAttachedToVisualTree();
            
            var source = AssociatedObject;
            if (source is { })
            {
                // NOTE: You need any kind of Background for hit testing to work. Transparent is fine, but null will not work. For Panel, null is default.
                source.PointerPressed += Source_PointerPressed;

                ListBoxItem? listBoxItem = source?.FindAncestorOfType<ListBoxItem>();
                if (listBoxItem is { ContextMenu: not null })
                {
                    listBoxItem.ContextMenu.Opened += ContextMenu_MenuOpened;
                }
            }
        }

        private void ContextMenu_MenuOpened(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            CancelDrag();
        }

        protected override void OnDetaching()
        {
            base.OnDetaching();

            var source = AssociatedObject;
            if (source is { })
            {
                source.PointerPressed -= Source_PointerPressed;

                if (source.ContextMenu != null)
                {
                    source.ContextMenu.Opened -= ContextMenu_MenuOpened;
                }
            }

            DetachKeyHandler();
            _parent = null;
        }

        /// <inheritdoc />
        protected override void OnDetachedFromVisualTree()
        {
        }

        private void Source_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            var target = TargetControl ?? AssociatedObject;
            if (target is { })
            {
                _parent = target.FindAncestorOfType<ItemsControl>();
                ItemsControl parentItemsControls = (ItemsControl)_parent;

                if (!(target.RenderTransform is TranslateTransform))
                {
                    target.RenderTransform = new TranslateTransform();
                }

                _previous = e.GetPosition(_parent);
                if (_parent != null)
                {
                    _parent.PointerMoved += Parent_PointerMoved;
                    _parent.PointerReleased += Parent_PointerReleased;
                }

                // Esc aborts the drag. Tunnel so it wins over whatever control has keyboard focus.
                DetachKeyHandler();
                _topLevel = TopLevel.GetTopLevel(target);
                _topLevel?.AddHandler(InputElement.KeyDownEvent, TopLevel_KeyDown, RoutingStrategies.Tunnel);

                ListBoxItem listBoxItem = target.FindAncestorOfType<ListBoxItem>();

                if (listBoxItem != null)
                {
                    //var SourceIndex = parentItemsControls.IndexFromContainer(listBoxItem);
                    listBoxItem.ZIndex = 999;
                    listBoxItem.Opacity = 0.8;
                }

                _whenPointerPressed = DateTime.Now;
            }
        }

        private ListBoxItem GetHoveredItem(ItemsControl listBox, Point pos, Control? target)
        {
            var children = listBox.GetLogicalChildren(); // ListBoxItem
            var visualsAtPos = listBox.GetVisualsAt(pos); // Border
            var itemsAtPos = visualsAtPos.Select(visual => ControlExtension.FindAncestor<ListBoxItem>((Control)visual)).ToArray(); // ContentPresenter
            return (ListBoxItem)children.Where(listBoxItem => listBoxItem != target).FirstOrDefault(childItem => itemsAtPos.Contains(childItem));
        }

        private void TopLevel_KeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && _parent != null)
            {
                CancelDrag();
                e.Handled = true;
            }
        }

        private void DetachKeyHandler()
        {
            _topLevel?.RemoveHandler(InputElement.KeyDownEvent, TopLevel_KeyDown);
            _topLevel = null;
        }

        private void CancelDrag()
        {
            var target = TargetControl ?? AssociatedObject;

            DetachKeyHandler();
            UpdateCursor(false);
            ReportHover(null);

            if (_parent != null)
            {
                _parent.PointerMoved -= Parent_PointerMoved;
                _parent.PointerReleased -= Parent_PointerReleased;
                _parent = null;
            }

            isDragging = false;

            if (target != null)
            {
                ListBoxItem listBoxItem = target.FindAncestorOfType<ListBoxItem>();
                listBoxItem.RenderTransform = new TranslateTransform();
                ItemsControl parentItemsControls = target.FindAncestorOfType<ItemsControl>();

                for (int i = 0; i < parentItemsControls.ItemCount; i++)
                {
                    var listBoxItemContainer = parentItemsControls.ContainerFromIndex(i);

                    listBoxItemContainer.Classes.Remove("draggingover");
                    listBoxItemContainer.ZIndex = 1;
                    listBoxItemContainer.Opacity = 1; // pointer-press dimmed the dragged item
                    var adornerLayer = AdornerLayer.GetAdornerLayer(listBoxItemContainer);

                    if (adornerLayer != null)
                    {
                        adornerLayer.Children.Clear();
                    }
                }
            }
        }

        private void Parent_PointerMoved(object? sender, PointerEventArgs args)
        {
            var target = TargetControl ?? AssociatedObject;
            if (target is { })
            {
                if (args.GetCurrentPoint(target).Properties.IsRightButtonPressed)
                {
                    CancelDrag();
                    return;
                }
            }
            if (isDragging)
            {
                UpdateCursor(true);
            }
            if (target is { })
            {
                Point pos = args.GetPosition(_parent);

                if (!isDragging && Math.Abs(pos.Y - _previous.Y) > DEADZONE)
                {
                    isDragging = true;
                }

                if (!isDragging)
                {
                    return;
                }

                ListBoxItem listBoxItem = target.FindAncestorOfType<ListBoxItem>();
                if (listBoxItem.RenderTransform is TranslateTransform tr)
                {
                    //tr.X += pos.X - _previous.X;
                    tr.Y += pos.Y - _previous.Y;
                }
                _previous = pos;

                ItemsControl parentItemsControls = target.FindAncestorOfType<ItemsControl>();
                ListBoxItem hoveredItem = GetHoveredItem(parentItemsControls, pos, listBoxItem);

                // check if dragging past the last item
                ListBoxItem? lastItem = (ListBoxItem)parentItemsControls.GetLogicalChildren().MaxBy(listBoxItem => ((ListBoxItem)listBoxItem).Bounds.Bottom);
                bool isPastLastItem = (lastItem != null) && (isPastLastItem = pos.Y > lastItem.Bounds.Bottom)
                    && pos.X > 0 && pos.X < parentItemsControls.Bounds.Width;

                for (int i = 0; i < parentItemsControls.ItemCount; i++)
                {
                    var listBoxItemContainer = parentItemsControls.ContainerFromIndex(i);
                    var adornerLayer = AdornerLayer.GetAdornerLayer(listBoxItemContainer);
                    adornerLayer.Children.Clear();
                }

                if (isPastLastItem)
                {
                    hoveredItem = lastItem;
                }

                // releasing outside the outline's left/right edges cancels, so that points nowhere
                if (hoveredItem is null || pos.X < 0 || pos.X > parentItemsControls.Bounds.Width)
                    ReportHover(null);

                if (hoveredItem is null)
                    return;
                
                int foundIndex = parentItemsControls.IndexFromContainer(hoveredItem);
                var relativePoint = args.GetPosition(hoveredItem);
                var isUpper = relativePoint.Y < hoveredItem.Bounds.Height / 2;
                int calculatedTargetIndex = isUpper ? foundIndex : foundIndex + 1;

                if (pos.X >= 0 && pos.X <= parentItemsControls.Bounds.Width)
                    ReportHover(isPastLastItem ? parentItemsControls.ItemCount : calculatedTargetIndex);

                if (hoveredItem != target)
                {
                    //hoveredItem.ZIndex = 1;
                    var (adornerElement, bottomEdge) = InsertIndicator.Resolve(
                        parentItemsControls, hoveredItem, isUpper && !isPastLastItem, skip: listBoxItem);
                    InsertIndicator.Show(adornerElement, bottomEdge, new CornerRadius(3, 0, 0, 3));
                }
            }
        }

        private void Parent_PointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            DetachKeyHandler();
            UpdateCursor(false);
            ReportHover(null);
            if (_parent is { })
            {
                var target = TargetControl ?? AssociatedObject;
                ListBoxItem listBoxItem = target.FindAncestorOfType<ListBoxItem>();
                if (listBoxItem != null)
                {
                    listBoxItem.RenderTransform = new TranslateTransform();
                }

                _parent.PointerMoved -= Parent_PointerMoved;
                _parent.PointerReleased -= Parent_PointerReleased;
                _parent = null;
                isDragging = false;

                ItemsControl parentItemsControls = target.FindAncestorOfType<ItemsControl>();
                Point pos = e.GetPosition(parentItemsControls);

                // check if dragging outside left/right bounds
                if (pos.X < 0 || pos.X > parentItemsControls.Bounds.Width)
                {
                    return;
                }

                double totalMilliseconds = DateTime.Now.Subtract((DateTime)_whenPointerPressed).TotalMilliseconds;
                // System.Diagnostics.Debug.WriteLine(totalMilliseconds);
                if (_whenPointerPressed == null || totalMilliseconds < 100)
                {
                    return;
                }

                ListBoxItem hoveredItem = GetHoveredItem(parentItemsControls, pos, listBoxItem);

                // check if dragging past the last item
                ListBoxItem? lastItem = (ListBoxItem)parentItemsControls.GetLogicalChildren().MaxBy(listBoxItem => ((ListBoxItem)listBoxItem).Bounds.Bottom);
                bool isPastLastItem = (lastItem != null) && (isPastLastItem = pos.Y > lastItem.Bounds.Bottom);

                int SourceIndex = parentItemsControls.IndexFromContainer(listBoxItem);
                int DestinationIndex = -1;
                int foundIndex = parentItemsControls.IndexFromContainer(hoveredItem);
                if (hoveredItem != null)
                {
                    
                    var relativePoint = e.GetPosition(hoveredItem);
                    var isUpper = relativePoint.Y < hoveredItem.Bounds.Height / 2;
                    DestinationIndex = isUpper ? foundIndex : foundIndex + 1;
                }

                if (isPastLastItem)
                {
                    DestinationIndex = parentItemsControls.ItemCount - 1;
                }

                for (int i = 0; i < parentItemsControls.ItemCount; i++)
                {
                    var listBoxItemContainer = parentItemsControls.ContainerFromIndex(i);

                    listBoxItemContainer.Classes.Remove("draggingover");
                    listBoxItemContainer.ZIndex = 1;
                    listBoxItemContainer.Opacity = 1;

                    var adornerLayer = AdornerLayer.GetAdornerLayer(listBoxItemContainer);

                    if (adornerLayer != null)
                    {
                        adornerLayer.Children.Clear();
                    }

                    // deselect all entries if this is a drag operation.
                    // else, this is a single click operation so don't deselect all entries.
                    if (-1 != DestinationIndex)
                    {
                        ((ListBoxItem)listBoxItemContainer).IsSelected = false;
                    }
                }

                if (SourceIndex != DestinationIndex && DestinationIndex > -1)
                {
                    //Debug.Print($"Moved {SourceIndex} to {DestinationIndex}, isPastLastItemBounds: {isPastLastItemBounds}");

                    if (!isPastLastItem && DestinationIndex > SourceIndex)
                    {
                        --DestinationIndex;
                    }

                    MessageBus.Current.SendMessage(new MoveItemMessage()
                    {
                        SourceIndex = SourceIndex,
                        DestinationIndex = DestinationIndex
                    });
                }
            }
        }
        
        private static void ReportHover(int? slot) =>
            MessageBus.Current.SendMessage(new DragHoverSlotMessage { Slot = slot });

        private void UpdateCursor(bool show)
        {
            if (_parent is { })
            {
                Window? window = TopLevel.GetTopLevel(_parent) as Window;
                if (window != null)
                {
                    window.Cursor = show ? new Cursor(StandardCursorType.DragMove) : Cursor.Default;
                }
            }
        }
    }
}