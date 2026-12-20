using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HandsLiftedApp.Controls;
using HandsLiftedApp.Core.Models.AppState;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Data.Models;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Extensions;
using HandsLiftedApp.Models.UI;
using ReactiveUI;
using Rect = Avalonia.Rect;

namespace HandsLiftedApp.Core.Views
{
    public partial class PlaylistSlidesView : UserControl
    {
        ItemsControl listBox;

        public PlaylistSlidesView()
        {
            InitializeComponent();

            listBox = this.FindControl<ItemsControl>("List");

            this.DataContextChanged += PlaylistSlidesView_DataContextChanged;

            this.AddHandler(RequestBringIntoViewEvent, (s, e) =>
            {
                //TODO write custom scroll handler
                //which takes into account the whole item container (not just slide within the item's listbox)
                //scrollViewer.Offset = new Vector(0, 0);
                //e.Handled = true;
            });

            MessageBus.Current.Listen<FocusSelectedItem>()
                .Subscribe(x =>
                {
                    // TODO add a flag so this can be conditionally skipped
                    // e.g. user can disable "auto follow mode" if they are busy editing elsewhere in the playlist
            
                    var container = listBox.GetRealizedContainers().FirstOrDefault(container =>
                    {
                        ListBoxWithoutKey listBoxWithoutKey = container.FindDescendantOfType<ListBoxWithoutKey>();
                        if (listBoxWithoutKey != null)
                            return (listBoxWithoutKey.SelectedIndex > -1);
            
                        return false;
                    });
            
                    ListBoxWithoutKey listBoxWithoutKey = container.FindDescendantOfType<ListBoxWithoutKey>();
            
                    if (listBoxWithoutKey == null)
                        return;
            
                    if (listBoxWithoutKey.SelectedIndex > -1)
                    {
                        Control control =
                            listBoxWithoutKey.ContainerFromIndex(listBoxWithoutKey
                                .SelectedIndex);
                        Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            BringDescendantIntoView(control, new Rect(control.Bounds.Size));
                        });
                    }
                });

            MessageBus.Current.Listen<NavigateToItemMessage>()
                .Subscribe(x =>
                {
                    void Navigate(bool retryAfterLayout)
                    {
                        // layout pass required, see https://github.com/AvaloniaUI/Avalonia/issues/9992#issuecomment-1408205703
                        var control = listBox.ContainerFromIndex(x.Index);
                        if (control is null || control.Bounds.Height <= 0)
                        {
                            // A just-inserted item has no container, or one that hasn't been measured yet (Bounds
                            // is empty and the scroll extent is stale), until layout has run; Loaded priority is
                            // after Layout/Render. Retry once.
                            if (retryAfterLayout)
                                Dispatcher.UIThread.Post(() => Navigate(false), DispatcherPriority.Loaded);
                            return;
                        }

                        Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            var GUTTER = 300;

                            // flash starts together with the scroll; its fade is long enough to outlast the spring
                            if (x.Flash)
                                control.FindDescendantOfType<ItemSlidesView>()?.Flash();

                            if (control.Bounds.Top < scrollViewer.Offset.Y + GUTTER || control.Bounds.Top >
                                (scrollViewer.Offset.Y + scrollViewer.Bounds.Height - GUTTER))
                            {
                                AnimateScrollTo(control.Bounds.Top + 4);
                            }
                        });
                    }

                    Dispatcher.UIThread.InvokeAsync(() => Navigate(true));
                });

            // the pin sits beside the ScrollViewer, not in it: forward the wheel so scrolling works over the pin too
            PinnedHeaderHost.PointerWheelChanged += (_, e) =>
            {
                CancelScrollAnimation();
                var max = Math.Max(0, scrollViewer.ScrollBarMaximum.Y);
                scrollViewer.Offset = new Vector(scrollViewer.Offset.X,
                    Math.Clamp(scrollViewer.Offset.Y - e.Delta.Y * 50, 0, max));
                e.Handled = true;
            };

            // user input takes over from an in-flight animated scroll
            scrollViewer.AddHandler(PointerWheelChangedEvent, (_, _) => CancelScrollAnimation(),
                RoutingStrategies.Tunnel);
            scrollViewer.AddHandler(PointerPressedEvent, (_, _) => CancelScrollAnimation(),
                RoutingStrategies.Tunnel);

            scrollViewer.GetObservable(Avalonia.Controls.ScrollViewer.OffsetProperty)
                .Subscribe(offset =>
                {
                    // the outline already shows the clicked item; don't let spy-scroll flick its selection
                    // through every item we pass on the way. The final frame clears the flag first, so one
                    // update is still sent on arrival.
                    if (_isScrollAnimating)
                        return;

                    var lastIndex = 0;

                    if (offset.Y == scrollViewer.ScrollBarMaximum.Y)
                    {
                        lastIndex = listBox.ItemCount - 1;
                    }
                    else if (offset.Y > Double.Epsilon)
                    {
                        for (int i = 0; i < listBox.ItemCount; i++)
                        {
                            var c = listBox.ContainerFromIndex(i);

                            if (c is null)
                                break;

                            if (c.Bounds.Top > Math.Round(offset.Y, 1))
                            {
                                break;
                            }

                            lastIndex = i;
                        }
                    }

                    MessageBus.Current.SendMessage(new SpyScrollUpdateMessage() { Index = lastIndex });
                });

            // Pinned header: separate from the spy-scroll subscription above, which returns early during an animated
            // scroll; the pin must keep following the scroll position then too.
            scrollViewer.GetObservable(Avalonia.Controls.ScrollViewer.OffsetProperty)
                .Subscribe(_ => UpdatePinnedHeader());
            // layout covers everything else that moves containers: add/remove/reorder, thumbnail size, window resize
            scrollViewer.LayoutUpdated += (_, _) => UpdatePinnedHeader();

            // Keep the same slides under the viewport when the thumbnail size slider changes.
            // Subscribed synchronously: the property-changed notification fires BEFORE the next layout pass, so the
            // old geometry is still intact when we capture the anchor.
            Globals.Instance.AppPreferences
                .WhenAnyValue(p => p.SlideThumbnailSizeMultiplier)
                .Skip(1)
                .Subscribe(_ => CaptureZoomAnchor());

            this.KeyDown += PlaylistSlidesView_KeyDown;
        }

        // ---- pinned header ----

        /// <summary>
        /// Distance from an item container's top to its header's top: the card's Margin="14" plus its 1 px border
        /// (ItemSlidesView Fallback template). Keep in step with that template.
        /// </summary>
        private const double CardHeaderInset = 15;

        private double _pinReserve;
        private bool _updatingPin;

        /// <summary>Height of the pinned header when it was last shown (0 until then); the scroll maths keeps clear of it.</summary>
        internal double PinReserve => _pinReserve;

        /// <summary>
        /// Points the pinned header copy at the topmost real item once its card has scrolled under the viewport top
        /// (see <see cref="PinnedHeaderResolver"/>), pushes it up while the next item arrives, and hides it otherwise.
        /// </summary>
        private void UpdatePinnedHeader()
        {
            if (_updatingPin)
                return;
            _updatingPin = true;
            try
            {
                PinPlacement? placement = null;
                var items = new List<Item>();
                if (scrollViewer.IsVisible)
                {
                    var candidates = new List<PinCandidate>();
                    for (var i = 0; i < listBox.ItemCount; i++)
                    {
                        var c = listBox.ContainerFromIndex(i);
                        if (c is null || c.Bounds.Height <= 0 || c.DataContext is not Item item)
                            break;
                        var top = c.TranslatePoint(default, scrollViewer)?.Y;
                        if (top is null)
                            break;
                        items.Add(item);
                        candidates.Add(new PinCandidate(top.Value, PinnedHeaderResolver.IsPinnable(item)));
                    }

                    // the push-up must use the pin's current height, not the one from the previous pass
                    if (PinnedHeaderHost.IsVisible && PinnedHeaderHost.Bounds.Height > 0)
                        _pinReserve = PinnedHeaderHost.Bounds.Height;

                    placement = PinnedHeaderResolver.Resolve(candidates, _pinReserve, CardHeaderInset);
                }

                if (placement is null)
                {
                    if (PinnedHeaderHost.IsVisible)
                        PinnedHeaderHost.IsVisible = false;
                    if (PinnedHeader.DataContext != null)
                        PinnedHeader.DataContext = null; // don't keep a removed item alive
                    return;
                }

                var pinned = items[placement.Value.Index];
                // Assign only on change (a re-assign mid title edit would reset the box). And never switch items while
                // the user is mid-action in the pin (typing a title, menu or flyout open): the action would land on
                // whichever item the pin shows when it completes. It catches up on the next layout/scroll after.
                if (!ReferenceEquals(PinnedHeader.DataContext, pinned)
                    && !(PinnedHeader.DataContext is Item shown && items.Contains(shown) && IsPinnedHeaderInUse()))
                    PinnedHeader.DataContext = pinned;

                // very tall headers (PowerPoint/PDF status rows) must not eat the viewport
                var maxHeight = Math.Max(120, scrollViewer.Bounds.Height * 0.4);
                if (Math.Abs(PinnedHeaderHost.MaxHeight - maxHeight) > 0.5)
                    PinnedHeaderHost.MaxHeight = maxHeight;

                if (!PinnedHeaderHost.IsVisible)
                    PinnedHeaderHost.IsVisible = true;

                var transform = (TranslateTransform)PinnedHeaderHost.RenderTransform!;
                if (Math.Abs(transform.Y - placement.Value.OffsetY) > 0.01)
                    transform.Y = placement.Value.OffsetY;

                if (PinnedHeaderHost.Bounds.Height > 0)
                    _pinReserve = PinnedHeaderHost.Bounds.Height;
            }
            finally
            {
                _updatingPin = false;
            }
        }

        /// <summary>True while the pinned header holds keyboard focus (title box) or has a context menu / flyout open.</summary>
        private bool IsPinnedHeaderInUse()
        {
            if (PinnedHeader.IsKeyboardFocusWithin)
                return true;
            return PinnedHeader.GetVisualDescendants().OfType<Control>()
                .Any(c => c.ContextMenu?.IsOpen == true || (c as Button)?.Flyout?.IsOpen == true);
        }

        // ---- thumbnail zoom: keep the viewport anchored ----

        private ListBoxItem? _zoomAnchorItem;
        private double _zoomAnchorFraction; // position of the viewport top within the anchor item (0 = its top, 1 = its bottom)
        private double _zoomAnchorPixels;   // used instead when the viewport top sits above the item (header area), which doesn't scale
        private bool _zoomAnchorUsesPixels;
        private bool _zoomRestorePending;

        /// <summary>
        /// Remembers which slide sits at the top of the viewport (and how far into it we are), then restores that
        /// after layout has applied the new thumbnail size. A plain pixel offset can't work: the wrap panel re-flows
        /// into a different number of rows, so the same slide ends up at a completely different Y.
        /// </summary>
        private void CaptureZoomAnchor()
        {
            // slider drag fires many changes before layout runs; keep the first anchor (still valid, it is an item)
            if (_zoomRestorePending)
                return;

            var item = listBox.GetVisualDescendants()
                .OfType<ListBoxItem>()
                .Where(i => i.IsEffectivelyVisible && i.Bounds.Height > 0)
                .Select(i => (Item: i, Top: i.TranslatePoint(default, scrollViewer)))
                .Where(t => t.Top.HasValue && t.Top.Value.Y + t.Item.Bounds.Height > 0.5) // bottom below viewport top
                .OrderBy(t => t.Top!.Value.Y)
                .ThenBy(t => t.Top!.Value.X)
                .Select(t => ((ListBoxItem Item, double Y)?)(t.Item, t.Top!.Value.Y))
                .FirstOrDefault();

            if (item is null)
                return;

            _zoomAnchorItem = item.Value.Item;
            var topInViewport = item.Value.Y; // <= 0 when the item straddles the viewport top
            if (topInViewport > 0)
            {
                // viewport top is above the item (item header/gap): that distance is fixed-size, not scaled
                _zoomAnchorUsesPixels = true;
                _zoomAnchorPixels = topInViewport;
            }
            else
            {
                _zoomAnchorUsesPixels = false;
                _zoomAnchorFraction = -topInViewport / item.Value.Item.Bounds.Height;
            }

            _zoomRestorePending = true;
            scrollViewer.LayoutUpdated += OnZoomLayoutUpdated;

            // stop restoring once layout has settled (after the last slider change of this burst)
            Dispatcher.UIThread.Post(() =>
            {
                scrollViewer.LayoutUpdated -= OnZoomLayoutUpdated;
                RestoreZoomAnchor();
                _zoomRestorePending = false;
                _zoomAnchorItem = null;
            }, DispatcherPriority.Background);
        }

        private void OnZoomLayoutUpdated(object? sender, EventArgs e) => RestoreZoomAnchor();

        private void RestoreZoomAnchor()
        {
            var item = _zoomAnchorItem;
            if (item is null || !item.IsEffectivelyVisible || item.Bounds.Height <= 0)
                return;

            var top = item.TranslatePoint(default, scrollViewer);
            if (top is null)
                return;

            // desired: the viewport top lands at the same place within the item as before
            var delta = _zoomAnchorUsesPixels
                ? -_zoomAnchorPixels
                : _zoomAnchorFraction * item.Bounds.Height;
            var targetY = scrollViewer.Offset.Y + top.Value.Y + delta;
            targetY = Math.Clamp(targetY, 0, Math.Max(0, scrollViewer.ScrollBarMaximum.Y));

            if (Math.Abs(targetY - scrollViewer.Offset.Y) >= 0.5)
            {
                CancelScrollAnimation();
                scrollViewer.Offset = new Vector(scrollViewer.Offset.X, targetY);
            }
        }

        // ---- animated scroll: critically damped spring ----

        /// <summary>
        /// Spring stiffness (natural frequency, rad/s). Higher = snappier. Settling time is roughly 6/ω
        /// regardless of distance (14 => ~0.4s).
        /// </summary>
        private const double ScrollSpringOmega = 14.0;

        // Incremented to cancel the in-flight frame loop (each frame callback checks the id it started with).
        private int _scrollAnimationId;
        private bool _isScrollAnimating;
        private double _scrollTargetY;
        private double _scrollVelocity; // px/s, kept across retargets so redirecting mid-scroll stays smooth

        private void CancelScrollAnimation()
        {
            _scrollAnimationId++;
            _isScrollAnimating = false;
            _scrollVelocity = 0;
        }

        /// <summary>
        /// Springs the playlist scroll position to <paramref name="targetY"/>. If a scroll is already in flight it is
        /// retargeted and keeps its current velocity (no restart). Wheel/click input cancels it.
        /// </summary>
        private void AnimateScrollTo(double targetY)
        {
            _scrollTargetY = Math.Clamp(targetY, 0, Math.Max(0, scrollViewer.ScrollBarMaximum.Y));

            if (_isScrollAnimating)
                return; // running loop picks up the new target

            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null || Math.Abs(_scrollTargetY - scrollViewer.Offset.Y) < 1)
            {
                scrollViewer.Offset = new Vector(scrollViewer.Offset.X, _scrollTargetY);
                return;
            }

            var id = ++_scrollAnimationId;
            _isScrollAnimating = true;
            _scrollVelocity = 0;
            TimeSpan? last = null;

            void Frame(TimeSpan now)
            {
                if (id != _scrollAnimationId)
                    return; // cancelled

                // cap dt so a stalled frame can't make a huge jump
                var dt = last is null ? 1.0 / 60 : Math.Min((now - last.Value).TotalSeconds, 1.0 / 20);
                last = now;

                // Exact analytic step of a critically damped spring (stable for any dt):
                //   x(t) = (x0 + (v0 + w*x0)*t) * e^(-w*t)
                //   v(t) = (v0 - w*(v0 + w*x0)*t) * e^(-w*t)
                var w = ScrollSpringOmega;
                var x0 = scrollViewer.Offset.Y - _scrollTargetY;
                var v0 = _scrollVelocity;
                var decay = Math.Exp(-w * dt);
                var c = v0 + w * x0;
                var x = (x0 + c * dt) * decay;
                var v = (v0 - w * c * dt) * decay;

                if (Math.Abs(x) < 0.5 && Math.Abs(v) < 5)
                {
                    // settled. Clear the flag first so the final Offset change still reaches the spy-scroll subscription
                    _isScrollAnimating = false;
                    _scrollVelocity = 0;
                    scrollViewer.Offset = new Vector(scrollViewer.Offset.X, _scrollTargetY);
                    return;
                }

                _scrollVelocity = v;
                var maxY = Math.Max(0, scrollViewer.ScrollBarMaximum.Y);
                scrollViewer.Offset = new Vector(scrollViewer.Offset.X, Math.Clamp(_scrollTargetY + x, 0, maxY));
                topLevel.RequestAnimationFrame(Frame);
            }

            topLevel.RequestAnimationFrame(Frame);
        }

        private void PlaylistSlidesView_DataContextChanged(object? sender, EventArgs e)
        {
            // var ctx = (Playlist<PlaylistStateImpl, ItemStateImpl>)this.DataContext;
            //
            // // todo dispose old one
            // ctx.WhenAnyValue(x => x.State.SelectedItemIndex)
            //     .ObserveOn(RxSchedulers.MainThreadScheduler)
            //     .Select(x => { return x == -1; })
            //     .Subscribe(x =>
            //     {
            //         if (x)
            //         {
            //             scrollViewer.Offset = new Vector(0, 0);
            //         }
            //     });
        }

        private void PlaylistSlidesView_KeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
        {
            
            //
            // switch (e.Key)
            // {
            //     case Key.PageDown:
            //     case Key.Right:
            //     case Key.Space:
            //         MessageBus.Current.SendMessage(new ActionMessage()
            //             { Action = ActionMessage.NavigateSlideAction.NextSlide });
            //         MessageBus.Current.SendMessage(new FocusSelectedItem());
            //
            //         e.Handled = true;
            //         break;
            //     case Key.PageUp:
            //     case Key.Left:
            //         MessageBus.Current.SendMessage(new ActionMessage()
            //             { Action = ActionMessage.NavigateSlideAction.PreviousSlide });
            //         MessageBus.Current.SendMessage(new FocusSelectedItem());
            //
            //         e.Handled = true;
            //         break;
            // }
        }

        // <summary>
        /// Attempts to bring a portion of the target visual into view by scrolling the content.
        /// </summary>
        /// <param name="target">The target visual.</param>
        /// <param name="targetRect">The portion of the target visual to bring into view.</param>
        /// <returns>True if the scroll offset was changed; otherwise false.</returns>
        public bool BringDescendantIntoView(Visual target, Rect targetRect)
        {
            ScrollContentPresenter presenter = (ScrollContentPresenter)scrollViewer.Presenter;

            if (presenter.Child?.IsEffectivelyVisible != true)
            {
                return false;
            }

            var scrollable = presenter.Child as ILogicalScrollable;
            var control = target as Control;

            if (scrollable?.IsLogicalScrollEnabled == true && control != null)
            {
                return scrollable.BringIntoView(control, targetRect);
            }

            var transform = target.TransformToVisual(presenter.Child);

            if (transform == null)
            {
                return false;
            }

            ContentPresenter controlParent = ControlExtension.FindAncestor<ContentPresenter>(control);

            var rect = targetRect.TransformToAABB(transform.Value);
            var offset = presenter.Offset;
            var result = false;

            var Ypadding = target.Bounds.Height * 1.1;

            if (rect.Bottom + Ypadding > offset.Y + presenter.Viewport.Height)
            {
                //if (Ypadding < scrollViewer.Bounds.Height)
                //{
                //    offset = offset.WithY(controlParent.Bounds.Y);
                //}
                //else
                //{
                offset = offset.WithY((rect.Bottom + Ypadding - presenter.Viewport.Height) +
                                      presenter.Child.Margin.Top);
                //}
                result = true;
            }

            // the pinned header covers the top of the viewport: keep the slide clear of it
            if (rect.Y - Ypadding - _pinReserve < offset.Y)
            {
                //if (Ypadding < scrollViewer.Bounds.Height)
                //{
                //    offset = offset.WithY(controlParent.Bounds.Y);
                //}
                //else
                //{
                offset = offset.WithY(rect.Y - Ypadding - _pinReserve);
                //}
                result = true;
            }

            if (rect.Right > offset.X + presenter.Viewport.Width)
            {
                offset = offset.WithX((rect.Right - presenter.Viewport.Width) + presenter.Child.Margin.Left);
                result = true;
            }

            if (rect.X < offset.X)
            {
                offset = offset.WithX(rect.X);
                result = true;
            }

            if (result)
            {
                // BUG: when this is executed, using the mouse to drag the scrollbar stops working!
                //presenter.Offset = offset;
                scrollViewer.Offset = offset;
            }

            return result;
        }
    }
}