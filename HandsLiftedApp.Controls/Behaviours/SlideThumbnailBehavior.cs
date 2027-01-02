using System;
using System.Collections.Generic;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Xaml.Interactivity;
using HandsLiftedApp.Behaviours;
using HandsLiftedApp.Core.Models;
using HandsLiftedApp.Core.Models.AppState;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;
using HandsLiftedApp.Extensions;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Controls.Behaviours
{
    /// <summary>
    /// Slide thumbnail input: a plain left click navigates to the slide; in a media group, shift/ctrl + left click
    /// marks slides (<see cref="SlideMarkHost"/>) without navigating; a left drag starts a slide drag-and-drop
    /// (all marked slides when a marked slide is dragged). Right-click never navigates. Also keeps the
    /// <c>marked</c> class of the owning <see cref="ListBoxItem"/> in sync with the marks and its <c>hidden</c> class in
    /// sync with <see cref="Slide.IsHidden"/> (a plain click on a hidden slide does nothing).
    /// Attached inside the ListBoxItem template, so <see cref="Behavior.AssociatedObject"/> is a template part.
    /// </summary>
    public sealed class SlideThumbnailBehavior : Behavior<Control>
    {
        /// <summary>
        /// Identifies the <seealso cref="TargetControl"/> avalonia property.
        /// </summary>
        public static readonly StyledProperty<Control?> TargetControlProperty =
            AvaloniaProperty.Register<DragControlBehavior, Control?>(nameof(TargetControl));

        private const string MarkedClass = "marked";
        private const string HiddenClass = "hidden";

        private Control? _parent;
        private Point? _pointerPressedInitialPoint;
        private PointerPressedEventArgs? _pointerPressedEventArgs;

        // The press this behavior saw, consumed by the matching release.
        private MouseButton _pressedButton = MouseButton.None;
        private KeyModifiers _pressedModifiers;

        // True from the moment a drag starts until the next press: a release that ends a drag never navigates.
        private bool _dragStarted;
        private bool _isDragging;

        private ISlideMarkHost? _subscribedHost;

        /// <summary>
        /// Gets or sets the target control to be moved around instead of <see cref="IBehavior.AssociatedObject"/>. This is a avalonia property.
        /// </summary>
        [ResolveByName]
        public Control? TargetControl
        {
            get => GetValue(TargetControlProperty);
            set => SetValue(TargetControlProperty, value);
        }

        protected override void OnAttached()
        {
            base.OnAttached();

            var source = AssociatedObject;
            if (source is { })
            {
                source.PointerPressed += Source_PointerPressed;
                source.PointerMoved += Source_PointerMoved;
                source.PointerReleased += Source_PointerReleased;
                source.DataContextChanged += Source_DataContextChanged;
            }
        }

        protected override void OnDetaching()
        {
            base.OnDetaching();

            var source = AssociatedObject;
            if (source is { })
            {
                source.PointerPressed -= Source_PointerPressed;
                source.PointerMoved -= Source_PointerMoved;
                source.PointerReleased -= Source_PointerReleased;
                source.DataContextChanged -= Source_DataContextChanged;
            }

            UnsubscribeMarks();
            if (_observedSlide != null) _observedSlide.PropertyChanged -= Slide_PropertyChanged;
            _observedSlide = null;
            _parent = null;
        }

        // Subscribe to the app-wide marks only while in the visual tree, so a thumbnail that leaves the tree is not
        // kept alive by the static marks instance.
        protected override void OnAttachedToVisualTree()
        {
            UnsubscribeMarks();
            _subscribedHost = SlideMarkHost.Current;
            if (_subscribedHost != null) _subscribedHost.PropertyChanged += Marks_PropertyChanged;
            SyncMarkedClass();
            ObserveSlide();
        }

        protected override void OnDetachedFromVisualTree()
        {
            UnsubscribeMarks();
            if (_observedSlide != null) _observedSlide.PropertyChanged -= Slide_PropertyChanged;
            _observedSlide = null;
        }

        private void UnsubscribeMarks()
        {
            if (_subscribedHost != null) _subscribedHost.PropertyChanged -= Marks_PropertyChanged;
            _subscribedHost = null;
        }

        private void Marks_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            // Version is raised on every change (also a shift-range change that keeps the same Count), once per
            // change, after the other properties - so reacting to it alone resyncs exactly once.
            if (e.PropertyName == nameof(ISlideMarkHost.Version)) SyncMarkedClass();
        }

        private void Source_DataContextChanged(object? sender, EventArgs e)
        {
            SyncMarkedClass();
            ObserveSlide();
        }

        private void SyncMarkedClass()
        {
            if (AssociatedObject is not { } source) return;
            if (FindListBoxItem(source) is not { } listBoxItem) return;
            var marked = SlideMarkHost.Current is { } host && source.DataContext is Slide slide && host.IsMarked(slide);
            listBoxItem.Classes.Set(MarkedClass, marked);
        }

        // The slide whose IsHidden drives the "hidden" class. Observed only while in the visual tree (like the marks),
        // so a thumbnail that leaves the tree is not kept alive by the slide.
        private Slide? _observedSlide;

        private void ObserveSlide()
        {
            var slide = AssociatedObject?.IsAttachedToVisualTree() == true ? AssociatedObject.DataContext as Slide : null;
            if (!ReferenceEquals(slide, _observedSlide))
            {
                if (_observedSlide != null) _observedSlide.PropertyChanged -= Slide_PropertyChanged;
                _observedSlide = slide;
                if (_observedSlide != null) _observedSlide.PropertyChanged += Slide_PropertyChanged;
            }

            SyncHiddenClass();
        }

        private void Slide_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(Slide.IsHidden)) return;
            // A re-import (Sync) may re-apply hidden flags off the UI thread; classes must change on it.
            if (Dispatcher.UIThread.CheckAccess()) SyncHiddenClass();
            else Dispatcher.UIThread.Post(SyncHiddenClass);
        }

        private void SyncHiddenClass()
        {
            if (AssociatedObject is not { } source) return;
            if (FindListBoxItem(source) is not { } listBoxItem) return;
            listBoxItem.Classes.Set(HiddenClass, source.DataContext is Slide { IsHidden: true });
        }

        private static ListBoxItem? FindListBoxItem(Control source) =>
            source.TemplatedParent as ListBoxItem ?? ControlExtension.FindAncestor<ListBoxItem>(source);

        /// <summary>The marks host when <paramref name="group"/> takes part in marking, else null.</summary>
        private static ISlideMarkHost? MarkHostFor(Item? group) =>
            SlideMarkHost.Current is { } host && host.CanMark(group) ? host : null;

        private void Source_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            var target = TargetControl ?? AssociatedObject;
            if (target is { })
            {
                var kind = e.GetCurrentPoint(target).Properties.PointerUpdateKind;
                _pressedButton = kind switch
                {
                    PointerUpdateKind.LeftButtonPressed => MouseButton.Left,
                    PointerUpdateKind.RightButtonPressed => MouseButton.Right,
                    PointerUpdateKind.MiddleButtonPressed => MouseButton.Middle,
                    _ => MouseButton.None,
                };
                _pressedModifiers = e.KeyModifiers;
                _dragStarted = false;

                if (_pressedButton == MouseButton.Left)
                {
                    // Only a left press can turn into a drag.
                    _pointerPressedInitialPoint = e.GetPosition(_parent);
                    _pointerPressedEventArgs = e;
                }
                else
                {
                    _pointerPressedInitialPoint = null;
                    _pointerPressedEventArgs = null;
                }

                if (_pressedButton == MouseButton.Right && target.DataContext is Slide slide
                    && SlideMarkHost.Current is { Count: > 0 } host && !host.IsMarked(slide))
                {
                    // The context menu then acts on this slide alone; a marked slide keeps the marks for the menu.
                    host.Clear();
                }

                // prevent default ListBox behaviour which would update the SelectedItemIndex (due to data binding) on click event, we want to control slide navigation ourselves - and NOT do anything if this becomes a drag event
                e.Handled = true;
            }
        }

        private void Source_PointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            var pressedButton = _pressedButton;
            var pressedModifiers = _pressedModifiers;
            var dragged = _dragStarted || _isDragging;

            _pressedButton = MouseButton.None;
            _pointerPressedInitialPoint = null;
            _pointerPressedEventArgs = null;
            _dragStarted = false;

            // Only a left click (press and release here, no drag in between) does anything. Right-click never
            // navigates: it opens the context menu, and taking the projector with it would be a live accident.
            if (pressedButton != MouseButton.Left || e.InitialPressMouseButton != MouseButton.Left || dragged) return;

            var target = TargetControl ?? AssociatedObject;
            if (target is { } && sender is Control parent)
            {
                var parentListBox = ControlExtension.FindAncestor<ListBoxWithoutKey>(parent);
                var sourceListBoxIndex = IndexInListBox(parent, parentListBox);

                if (parent.DataContext is Slide slide && sourceListBoxIndex > -1)
                {
                    if (parentListBox.DataContext is Item item)
                    {
                        if (MarkHostFor(item) is { } marks && item is MediaGroupItem group)
                        {
                            var gesture = GestureFor(pressedModifiers);
                            marks.Click(slide, group, gesture);
                            if (gesture != SlideMarkGesture.None) return; // marking never navigates
                        }

                        // A hidden slide can't be taken live by a plain click (it can still be marked, above, and
                        // right-clicked for its menu): that is what hiding is for.
                        if (slide.IsHidden) return;

                        var slideReference = new SlideReference()
                            { ItemUUID = item.UUID, SlideIndex = sourceListBoxIndex };
                        Log.Information("OnSlideClickCommand {SlideReference}", slideReference);

                        MessageBus.Current.SendMessage(new NavigateToSlideReferenceAction() { SlideReference = slideReference });
                    }
                }
            }
        }

        private static SlideMarkGesture GestureFor(KeyModifiers modifiers)
        {
            if (modifiers.HasFlag(KeyModifiers.Shift)) return SlideMarkGesture.Shift;
            if (modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta)) return SlideMarkGesture.Ctrl;
            return SlideMarkGesture.None;
        }

        private static int IndexInListBox(Control parent, ListBoxWithoutKey? parentListBox)
        {
            if (parentListBox == null) return -1;
            var parentListBoxItem = ControlExtension.FindAncestor<ListBoxItem>(parent);
            for (var idx = 0; idx < parentListBox.Items.Count; idx++)
            {
                if (parentListBox.ContainerFromIndex(idx) == parentListBoxItem)
                    return idx;
            }

            return -1;
        }

        private void Source_PointerMoved(object? sender, PointerEventArgs e)
        {
            var target = TargetControl ?? AssociatedObject;
            if (target is { })
            {
                if (!_isDragging && _pointerPressedInitialPoint != null && _pressedButton == MouseButton.Left)
                {
                    Point pos = e.GetPosition(_parent);
                    if (Math.Abs(pos.Y - _pointerPressedInitialPoint.Value.Y) > 6 || Math.Abs(pos.X - _pointerPressedInitialPoint.Value.X) > 6) // deadzone
                    {
                        if (_pointerPressedEventArgs != null)
                            StartDrag(target, _pointerPressedEventArgs);
                    }
                }
            }
        }

        private async void StartDrag(Control parent, PointerPressedEventArgs e)
        {
            _isDragging = true;
            _dragStarted = true;
            _pointerPressedInitialPoint = null;
            _pointerPressedEventArgs = null;

            try
            {
                var dragData = new DataTransfer();

                var parentListBox = ControlExtension.FindAncestor<ListBoxWithoutKey>(parent);
                var sourceListBoxIndex = IndexInListBox(parent, parentListBox);

                if (parent.DataContext is Slide slide && sourceListBoxIndex > -1)
                {
                    if (parentListBox!.DataContext is Item sourceItem)
                    {
                        IReadOnlyList<int> indices = new[] { sourceListBoxIndex };
                        if (MarkHostFor(sourceItem) is { } marks && sourceItem is MediaGroupItem group)
                        {
                            if (marks.IsMarked(slide))
                            {
                                var resolved = marks.ResolveIndices(slide, group);
                                if (resolved.Count > 0) indices = resolved;
                            }
                            else if (marks.Count > 0)
                            {
                                // Dragging an unmarked slide drags it alone and drops the marks.
                                marks.Clear();
                            }
                        }

                        dragData.Add(DataTransferItem.Create(SlideDragDropCustomDataFormat.Format,
                            new SlideDragDropCustomDataFormat()
                            {
                                SourceItemUUID = sourceItem.UUID,
                                SourceSlideIndex = indices[0],
                                SourceSlideIndices = indices,
                            }));

                        await DragDrop.DoDragDropAsync(e, dragData, DragDropEffects.Copy);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Slide drag failed");
            }
            finally
            {
                // _dragStarted stays true until the next press, so a release that arrives after the drag ends
                // still does not navigate.
                _isDragging = false;
                _pointerPressedInitialPoint = null;
                _pointerPressedEventArgs = null;
            }
        }
    }
}
