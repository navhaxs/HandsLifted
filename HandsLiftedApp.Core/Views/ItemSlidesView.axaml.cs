using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.VisualTree;
using HandsLiftedApp.Controls.Messages;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.ViewModels;
using HandsLiftedApp.Core.Views;
using HandsLiftedApp.Core.Views.Confirmation;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using Material.Icons;
using Material.Icons.Avalonia;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Controls
{
    public partial class ItemSlidesView : UserControl
    {
        public ItemSlidesView()
        {
            InitializeComponent();

            if (Design.IsDesignMode)
            {
                //this.DataContext = new SectionHeadingItem<ItemStateImpl>();
                //this.DataContext = PlaylistUtils.CreateSong();
            }
        }

        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
        }

        private static readonly Animation FlashAnimation = new()
        {
            // long enough to outlast the scroll spring (~0.4s), since the flash now starts with the scroll
            Duration = TimeSpan.FromMilliseconds(1600),
            Easing = new CubicEaseOut(),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.45) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 0.0) } },
            }
        };

        private CancellationTokenSource? _flashCts;

        /// <summary>
        /// Momentarily highlights this item's header, then fades the highlight out.
        /// </summary>
        public void Flash()
        {
            // x:Name inside a DataTemplate doesn't generate a field, so find the overlay by class
            var overlay = this.GetVisualDescendants().OfType<Border>()
                .FirstOrDefault(b => b.Classes.Contains("flash-overlay"));
            if (overlay is null)
                return;

            _flashCts?.Cancel();
            _flashCts?.Dispose();
            var cts = new CancellationTokenSource();
            _flashCts = cts;

            _ = FlashAnimation.RunAsync(overlay, cts.Token);
        }

        public void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // TODO: if follow mode enabled
            // (and have UI to "recentre" like in google maps)
            //MessageBus.Current.SendMessage(new FocusSelectedItem());


            // TODO: 'on click' event - NOT just 'on clicked AND index has changed'
            // https://github.com/AvaloniaUI/Avalonia/discussions/7182
            //MessageBus.Current.SendMessage(new OnSelectionClickedMessage());
        }

        internal class OnSelectionClickedMessage
        {
            //public Item<ItemStateImpl> SourceItem { get; set; }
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

        private void ItemBorder_OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            var border = (Border)sender!;
            border.Classes.Add("fade-in");
            SetupDesignDrop(border);
        }

        // ---- a design dragged from the gallery ----

        // what is showing a design overlay
        private readonly List<Control> _designTargets = new();

        // The whole item block takes the drag: its header as well as its slides.
        private void SetupDesignDrop(Border border)
        {
            foreach (var routedEvent in new[]
                     {
                         DragDrop.DragEnterEvent, DragDrop.DragOverEvent, DragDrop.DragLeaveEvent, DragDrop.DropEvent
                     })
            {
                // the border may be attached again: removing first subscribes once
                border.RemoveHandler(routedEvent, OnItemDrag);
                border.AddHandler(routedEvent, OnItemDrag);
            }
        }

        private void OnItemDrag(object? sender, DragEventArgs e)
        {
            var border = (Border)sender!;
            var path = ((e.Source as Visual)?.GetSelfAndVisualAncestors() ?? Enumerable.Empty<Visual>())
                .TakeWhile(v => v != border)
                .ToList();

            if (e.DataTransfer.TryGetValue(DesignDragData.Format) is not { } dragged)
            {
                // drops are allowed on the whole block for designs: the rest stays refused outside the slides
                if (!path.Any(v => v is Grid { Name: "DropContainer" })) e.DragEffects = DragDropEffects.None;
                return;
            }

            e.Handled = true;
            if (e.RoutedEvent == DragDrop.DragLeaveEvent)
            {
                ShowDesignOverlays(Array.Empty<Control>(), "");
                return;
            }

            var playlist = Globals.Instance.MainViewModel.Playlist;
            var theme = playlist.Designs.FirstOrDefault(t => t.Id == dragged.ThemeId);
            var item = border.DataContext as Item;
            var (plan, targets) = theme != null && item != null
                ? PlanDesignDrop(theme, item, border, path)
                : default;

            if (plan == null)
            {
                ShowDesignOverlays(Array.Empty<Control>(), "");
                e.DragEffects = DragDropEffects.None;
                return;
            }

            e.DragEffects &= DragDropEffects.Copy;
            if (e.RoutedEvent == DragDrop.DropEvent)
            {
                ShowDesignOverlays(Array.Empty<Control>(), "");
                DesignDropApply.Execute(playlist, item!, theme!, plan);
                return;
            }

            ShowDesignOverlays(targets!, plan.Text);
        }

        // What a drop here would do, and what to draw it over. A group takes a design on its header (every slide) or
        // on a thumbnail (that slide, or the marked ones); any other item anywhere in its block.
        private static (DesignDropPlan? Plan, Control[]? Targets) PlanDesignDrop(BaseSlideTheme theme, Item item,
            Border border, IReadOnlyList<Visual> path)
        {
            if (item is not MediaGroupItemInstance group || path.Any(v => v is Grid { Name: "ItemHeaderArea" }))
                return (DesignDrop.Plan(theme, item), new Control[] { border });

            if (path.OfType<ListBoxItem>().FirstOrDefault() is not { DataContext: CustomSlide slide } thumbnail
                || thumbnail.FindAncestorOfType<ListBoxWithoutKey>() is not { } list)
                return default;

            var marked = SlideMarks.Instance.Resolve(slide, group).OfType<CustomSlide>().ToList();
            var plan = DesignDrop.Plan(theme, group, slide, marked);
            return (plan, plan?.Slides.Select(s => list.ContainerFromItem(s)).OfType<Control>().ToArray());
        }

        private void ShowDesignOverlays(IReadOnlyList<Control> targets, string text)
        {
            foreach (var old in _designTargets.Except(targets)) DesignDropOverlay.Clear(old);
            _designTargets.Clear();
            foreach (var target in targets)
            {
                DesignDropOverlay.Show(target, text);
                _designTargets.Add(target);
            }
        }

        private int FindItemIndexOf(Grid dropContainer, DragEventArgs e)
        {
            var listBox = dropContainer.FindDescendantOfType<ListBoxWithoutKey>();
            Debug.Print(e.GetPosition(listBox).ToString());

            var matchIdx = -1;
            // work out where we are dragging to

            if (listBox.Items.Count == 0)
            {
                // always target first element if empty
                return 0;
            }

            for (var idx = 0; idx < listBox.Items.Count; idx++)
            {
                var listBoxItem = listBox.ContainerFromIndex(idx);
                var relativePos = e.GetPosition(listBoxItem);
                var isIntersect = relativePos.X <= listBoxItem.Bounds.Width
                                  && relativePos.Y <= listBoxItem.Bounds.Height;
                if (isIntersect)
                {
                    matchIdx = idx;
                    break;
                }

                bool isVeryLastItem = idx == listBox.Items.Count - 1;
                if (isVeryLastItem)
                {
                    matchIdx = listBox.Items.Count;
                    break;
                }

                bool isPosWithinCurrentRow = relativePos.Y <= listBoxItem.Bounds.Height;
                if (!isPosWithinCurrentRow)
                    continue;

                // lookahead to next item
                var nextListBoxItem = listBox.ContainerFromIndex(idx + 1);
                bool isLastColInRow = !nextListBoxItem?.Bounds.Y.Equals(listBoxItem.Bounds.Y) ?? false;
                if (isLastColInRow)
                {
                    matchIdx = idx + 1;
                    break;
                }

                // Debug.Print($"{idx} {relativePos.ToString()} {isIntersect}");
            }

            Debug.Print($"MatchIdx={matchIdx}");
            return matchIdx;
        }

        void SetupDnd(Grid dropContainer)
        {
            Control? lastAdornerElement = null;

            void ClearAdorner()
            {
                if (lastAdornerElement == null) return;
                AdornerLayer.GetAdornerLayer(lastAdornerElement)?.Children.Clear();
                lastAdornerElement = null;
            }

            void ShowInsertAdorner(int insertIndex)
            {
                var listBox = dropContainer.FindDescendantOfType<ListBoxWithoutKey>();
                if (listBox == null || insertIndex < 0) return;

                Control? target;
                bool onRight;

                if (insertIndex >= listBox.Items.Count)
                {
                    target = listBox.ContainerFromIndex(listBox.Items.Count - 1);
                    onRight = true;
                }
                else
                {
                    target = listBox.ContainerFromIndex(insertIndex);
                    onRight = false;
                }

                if (target == null || target == lastAdornerElement) return;

                ClearAdorner();

                var adornerLayer = AdornerLayer.GetAdornerLayer(target);
                if (adornerLayer == null) return;

                var indicator = new Border
                {
                    BorderThickness = onRight ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0),
                    BorderBrush = new SolidColorBrush(Color.Parse("#9a93cd")),
                    IsHitTestVisible = false
                };
                adornerLayer.Children.Add(indicator);
                AdornerLayer.SetAdornedElement(indicator, target);
                lastAdornerElement = target;
            }

            // A design is the item block's business (OnItemDrag): these handlers leave it alone.
            void DragOver(object? sender, DragEventArgs e)
            {
                if (e.DataTransfer.Contains(DesignDragData.Format)) return;

                if (e.Source is Control c && c.Name == "MoveTarget")
                    e.DragEffects = e.DragEffects & DragDropEffects.Move;
                else
                    e.DragEffects = e.DragEffects & DragDropEffects.Copy;

                if (!e.DataTransfer.Contains(DataFormat.Text)
                    && !e.DataTransfer.Contains(DataFormat.File)
                    && !e.DataTransfer.Contains(SlideDragDropCustomDataFormat.Format))
                {
                    e.DragEffects = DragDropEffects.None;
                    return;
                }

                if (e.DataTransfer.Contains(SlideDragDropCustomDataFormat.Format))
                {
                    var insertIndex = FindItemIndexOf(dropContainer, e);
                    ShowInsertAdorner(insertIndex);
                }
            }

            void DragLeave(object? sender, DragEventArgs e)
            {
                if (e.DataTransfer.Contains(DesignDragData.Format)) return;

                ClearAdorner();
            }

            async void Drop(object? sender, DragEventArgs e)
            {
                if (e.DataTransfer.Contains(DesignDragData.Format)) return;

                if (e.Source is Control c && c.Name == "MoveTarget")
                    e.DragEffects = e.DragEffects & DragDropEffects.Move;
                else
                    e.DragEffects = e.DragEffects & DragDropEffects.Copy;

                ClearAdorner();

                var destSlideIndex = FindItemIndexOf(dropContainer, e);

                if (destSlideIndex > -1 && sender is Control { DataContext: Item destItem })
                {
                    if (e.DataTransfer.Contains(SlideDragDropCustomDataFormat.Format))
                    {
                        var sourceSlideReference =
                            e.DataTransfer.TryGetValue(SlideDragDropCustomDataFormat.Format)!;

                        MessageBus.Current.SendMessage(new MoveSlideCommand()
                        {
                            SourceItemUUID = sourceSlideReference.SourceItemUUID,
                            SourceSlideIndex = sourceSlideReference.SourceSlideIndex,
                            SourceSlideIndices = sourceSlideReference.SourceSlideIndices is { Count: > 0 } dragged
                                ? dragged
                                : new[] { sourceSlideReference.SourceSlideIndex },
                            DestItemUUID = destItem.UUID,
                            DestSlideIndex = destSlideIndex
                        });
                    }
                    else if (e.DataTransfer.Contains(DataFormat.File))
                    {
                        var files = e.DataTransfer.TryGetFiles() ?? Array.Empty<IStorageItem>();
                        MessageBus.Current.SendMessage(new AddFilesToGroupItemCommand()
                        {
                            SourceFiles = files,
                            DestItemUUID = destItem.UUID,
                            DestSlideIndex = destSlideIndex
                        });
                    }
                }
            }

            dropContainer.AddHandler(DragDrop.DropEvent, Drop);
            dropContainer.AddHandler(DragDrop.DragOverEvent, DragOver);
            dropContainer.AddHandler(DragDrop.DragLeaveEvent, DragLeave);
        }

        private void DropContainer_OnAttachedToLogicalTree(object? sender, LogicalTreeAttachmentEventArgs e)
        {
            SetupDnd(sender as Grid);
            SetupHoverInsert(sender as Grid);
            SetupTextMode(sender as Grid);
        }

        // Text mode for song items: swaps the thumbnail list's ItemTemplate for the lyric-text one (resource
        // "TextModeItemTemplate"), keeping the same grid layout. Swapped here rather than via a style because
        // the thumbnail ItemTemplate is a local value, which would beat a style setter.
        private void SetupTextMode(Grid? dropContainer)
        {
            if (dropContainer?.DataContext is not SongItemInstance) return;
            var listBox = dropContainer.Children.OfType<ListBoxWithoutKey>().FirstOrDefault();
            if (listBox == null) return;
            var prefs = Globals.Instance.AppPreferences;
            if (prefs == null) return;

            // remember the thumbnail template on first setup: on a re-attach the list may already be in text mode
            if (listBox.Tag is not Avalonia.Controls.Templates.IDataTemplate)
                listBox.Tag = listBox.ItemTemplate;
            var thumbnailTemplate = (Avalonia.Controls.Templates.IDataTemplate)listBox.Tag;
            var textTemplate = (Avalonia.Controls.Templates.IDataTemplate)this.FindResource("TextModeItemTemplate")!;

            void Apply()
            {
                var wanted = prefs.SlidesTextMode ? textTemplate : thumbnailTemplate;
                if (!ReferenceEquals(listBox.ItemTemplate, wanted)) listBox.ItemTemplate = wanted;
            }

            void OnPrefsChanged(object? s, System.ComponentModel.PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(prefs.SlidesTextMode)) Apply();
            }

            // the same visual may be detached and re-attached (e.g. when the playlist view is rebuilt)
            prefs.PropertyChanged += OnPrefsChanged;
            dropContainer.DetachedFromLogicalTree += (_, _) => prefs.PropertyChanged -= OnPrefsChanged;
            Apply();
        }

        // Hover-reveal "+" button in the gaps between slide thumbnails (and before the
        // first / after the last), for inserting a new MediaGroupItem.GroupItem via the
        // same "Add Media" / "Add Custom Slide" options MediaGroupItemEditor offers.
        // Only applies to MediaGroupItemInstance - other item types don't support arbitrary insertion.
        //
        // The button lives on "InsertOverlay", a plain Canvas sibling of the ListBoxWithoutKey
        // with no Background set, so it never intercepts hit-testing itself (only its Button
        // child does) - existing slide selection/DnD on the list underneath is unaffected.
        // Position is computed as the true midpoint between two adjacent slide containers
        // (via TranslatePoint into the overlay's own coordinate space) rather than being
        // anchored to one container's edge, so it lands in the visual gap instead of overlapping
        // thumbnail content. "Nearest gap, with hysteresis" hit-testing (bigger radius to leave
        // than to enter) avoids the flicker a hard edge/boundary test causes once the button
        // itself is hovered.
        void SetupHoverInsert(Grid dropContainer)
        {
            if (dropContainer?.DataContext is not MediaGroupItemInstance mediaGroupItemInstance) return;

            var overlay = dropContainer.Children.OfType<Canvas>().FirstOrDefault(c => c.Name == "InsertOverlay");
            if (overlay == null) return;

            const double buttonSize = 22;
            const double enterRadius = 22;
            const double exitRadius = 34;

            Button? insertButton = null;
            Avalonia.Controls.Shapes.Line? gapLine = null;
            int? shownInsertIndex = null;

            void Add(int insertIndex, MediaGroupItem.GroupItem item, string description)
            {
                var index = Math.Clamp(insertIndex, 0, mediaGroupItemInstance.Items.Count);
                // a slide block is shared, and may be open in its editor
                if (mediaGroupItemInstance is SlideBlockItemInstance block)
                    SlideBlockEdits.Insert(block, index, new[] { item }, description);
                else GroupSlideEdits.Insert(mediaGroupItemInstance, index, item, description);
            }

            MenuFlyout BuildInsertFlyout(Func<int> resolveInsertIndex)
            {
                var flyout = new MenuFlyout { Placement = PlacementMode.Bottom };

                var addMedia = new MenuItem { Header = "Add Media" };
                addMedia.Click += async (_, _) =>
                {
                    // Unlike a SlideItem/CustomSlide, a MediaItem with no SourceMediaFilePath
                    // yet renders no Slide at all (CreateItem.GenerateMediaContentSlide returns
                    // null for it), so GenerateSlides() would just silently drop it - browse for
                    // the file up front instead, matching MediaItemEditor's BrowseButton_OnClick.
                    var topLevel = TopLevel.GetTopLevel(this);
                    if (topLevel == null) return;

                    var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = "Select Media File",
                        AllowMultiple = false,
                        FileTypeFilter = new[]
                        {
                            new FilePickerFileType("Image files") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.gif", "*.bmp", "*.webp" } },
                            new FilePickerFileType("Video files") { Patterns = new[] { "*.mp4", "*.mov", "*.avi", "*.mkv", "*.webm" } },
                            new FilePickerFileType("All files") { Patterns = new[] { "*.*" } },
                        }
                    });

                    var filePath = files.Count > 0 ? files[0].TryGetLocalPath() : null;
                    if (filePath == null) return;

                    string localizedMediaPath;
                    try
                    {
                        localizedMediaPath = PortableAssetCopier.ImportIntoMediaLibrary(
                            filePath, Globals.Instance.AppPreferences?.MediaLibraryPath);
                    }
                    catch (MediaLibraryNotConfiguredException ex)
                    {
                        Log.Warning(ex, "Cannot add media to group: Media Library not configured");
                        GoogleSlidesReauthWindow.ShowError("Media Library Not Configured", ex.Message);
                        return;
                    }

                    Add(resolveInsertIndex(),
                        new MediaGroupItem.MediaItem { SourceMediaFilePath = localizedMediaPath }, "Add Media");
                };

                var addSlide = new MenuItem { Header = "Add Custom Slide" };
                addSlide.Click += (_, _) =>
                {
                    Add(resolveInsertIndex(),
                        new MediaGroupItem.SlideItem { SlideData = new CustomSlide() }, "Add Custom Slide");
                };

                flyout.Items.Add(addMedia);
                flyout.Items.Add(addSlide);
                return flyout;
            }

            Button EnsureButton()
            {
                if (insertButton != null) return insertButton;

                insertButton = new Button
                {
                    Width = buttonSize,
                    Height = buttonSize,
                    Padding = new Thickness(0),
                    CornerRadius = new CornerRadius(buttonSize / 2),
                    Background = new SolidColorBrush(Color.Parse("#724bab")),
                    Foreground = Brushes.White,
                    Content = new MaterialIcon { Kind = MaterialIconKind.Plus, Width = 16, Height = 16 },
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    IsVisible = false
                };
                overlay.Children.Add(insertButton);
                return insertButton;
            }

            // Behind the button (inserted at index 0 so later Children.Add calls for the
            // button stay on top), only drawn for gaps that sit between two thumbnails -
            // not the before-first/after-last edge positions.
            Avalonia.Controls.Shapes.Line EnsureLine()
            {
                if (gapLine != null) return gapLine;

                gapLine = new Avalonia.Controls.Shapes.Line
                {
                    Stroke = new SolidColorBrush(Color.Parse("#724bab")),
                    StrokeThickness = 2,
                    IsHitTestVisible = false,
                    IsVisible = false
                };
                overlay.Children.Insert(0, gapLine);
                return gapLine;
            }

            void HideButton()
            {
                if (insertButton != null) insertButton.IsVisible = false;
                if (gapLine != null) gapLine.IsVisible = false;
                shownInsertIndex = null;
            }

            void ShowButtonAt(Point center, int insertIndex, bool isBetweenTwo, double gapHeight)
            {
                var button = EnsureButton();
                if (shownInsertIndex != insertIndex)
                {
                    button.Flyout = BuildInsertFlyout(() => insertIndex);
                    shownInsertIndex = insertIndex;
                }

                Canvas.SetLeft(button, center.X - buttonSize / 2);
                Canvas.SetTop(button, center.Y - buttonSize / 2);
                button.IsVisible = true;

                var line = EnsureLine();
                if (isBetweenTwo)
                {
                    line.StartPoint = new Point(center.X, center.Y - gapHeight / 2);
                    line.EndPoint = new Point(center.X, center.Y + gapHeight / 2);
                    line.IsVisible = true;
                }
                else
                {
                    line.IsVisible = false;
                }
            }

            // One point per valid insertion index (0..count): the midpoint of the gap it
            // represents. A gap between two same-row items sits between their edges; a gap
            // before the first item in a (possibly wrapped) row sits just left of it.
            //
            // Positions come from "PART_Thumbnail" (the ListBoxItem control template's actual
            // thumbnail-image element), not the container's own rect, for both axes:
            //  - Y: the container also includes the slide number/label strip docked below the
            //    thumbnail, so centering on the container sits low, inside that strip.
            //  - X: PART_Thumbnail is HorizontalAlignment="Left" inside the container and keeps
            //    a fixed (16:9) aspect ratio, so a container can be wider than the thumbnail it
            //    holds - using the container's edges biases the midpoint towards whichever
            //    neighbour's container happens to have more trailing whitespace.
            List<(Point Center, int InsertIndex, bool IsBetweenTwo, double GapHeight)> ComputeGapPoints(ListBoxWithoutKey listBox)
            {
                var points = new List<(Point Center, int InsertIndex, bool IsBetweenTwo, double GapHeight)>();
                var count = listBox.Items.Count;

                var visualRects = new Rect?[count];
                for (var i = 0; i < count; i++)
                {
                    var container = listBox.ContainerFromIndex(i);
                    if (container == null) continue;

                    var thumbnail = container.GetVisualDescendants().OfType<Control>()
                        .FirstOrDefault(v => v.Name == "PART_Thumbnail");
                    var target = (Visual?)thumbnail ?? container;
                    var topLeft = target.TranslatePoint(new Point(0, 0), overlay) ?? default;
                    visualRects[i] = new Rect(topLeft, target.Bounds.Size);
                }

                for (var i = 0; i < count; i++)
                {
                    if (visualRects[i] is not { } r) continue;
                    var y = r.Y + r.Height / 2;

                    var sameRowAsPrevious = i > 0 && visualRects[i - 1] is { } prev && Math.Abs(prev.Y - r.Y) < 1;
                    points.Add(sameRowAsPrevious
                        ? (new Point((visualRects[i - 1]!.Value.Right + r.X) / 2, y), i, true, Math.Max(visualRects[i - 1]!.Value.Height, r.Height))
                        : (new Point(Math.Max(r.X / 2, 0), y), i, false, r.Height));

                    if (i == count - 1)
                    {
                        points.Add((new Point(r.Right + 16, y), count, false, r.Height));
                    }
                }

                return points;
            }

            void PointerMoved(object? sender, PointerEventArgs e)
            {
                var listBox = dropContainer.FindDescendantOfType<ListBoxWithoutKey>();
                if (listBox == null || listBox.Items.Count == 0) return;

                var pos = e.GetPosition(overlay);

                (Point Center, int InsertIndex, bool IsBetweenTwo, double GapHeight)? nearest = null;
                var nearestDistance = double.MaxValue;
                foreach (var gap in ComputeGapPoints(listBox))
                {
                    var dx = pos.X - gap.Center.X;
                    var dy = pos.Y - gap.Center.Y;
                    var distance = Math.Sqrt(dx * dx + dy * dy);
                    if (distance < nearestDistance)
                    {
                        nearestDistance = distance;
                        nearest = gap;
                    }
                }

                var radius = shownInsertIndex != null ? exitRadius : enterRadius;
                if (nearest != null && nearestDistance <= radius)
                {
                    ShowButtonAt(nearest.Value.Center, nearest.Value.InsertIndex, nearest.Value.IsBetweenTwo, nearest.Value.GapHeight);
                }
                else
                {
                    HideButton();
                }
            }

            void PointerExited(object? sender, PointerEventArgs e) => HideButton();

            JustifiedWrapPanel? emptyStatePlaceholder = null;

            void UpdateEmptyState()
            {
                var listBox = dropContainer.FindDescendantOfType<ListBoxWithoutKey>();
                var isEmpty = listBox == null || listBox.Items.Count == 0;

                if (isEmpty && emptyStatePlaceholder == null)
                {
                    // Decorative circle+icon only - the click target is the whole thumbnail-sized
                    // Button below (thumbnailButton), not this.
                    var plusCircle = new Border
                    {
                        Width = buttonSize,
                        Height = buttonSize,
                        CornerRadius = new CornerRadius(buttonSize / 2),
                        Background = new SolidColorBrush(Color.Parse("#724bab")),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new MaterialIcon
                        {
                            Kind = MaterialIconKind.Plus,
                            Width = 16,
                            Height = 16,
                            Foreground = Brushes.White,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    };

                    // Reproduces ListBoxItem.axaml's own template geometry (DockPanel label
                    // strip docked bottom, then a left-aligned 16:9 Viewbox filling what's
                    // left) instead of computing pixel sizes ourselves, so Avalonia's layout
                    // engine derives the exact same thumbnail rect a real slide would get -
                    // including the "#PART_Thumbnail.Bounds" -> sibling.Width/Height binding
                    // trick ListBoxItem.axaml itself uses to size Border#PART_Border.
                    var mainViewModel = Globals.Instance.MainViewModel;

                    var slideNumberProbe = new TextBlock { Text = "0", Opacity = 0, IsHitTestVisible = false };
                    slideNumberProbe.Classes.Add("slideNumber");
                    DockPanel.SetDock(slideNumberProbe, Dock.Left);

                    var labelStrip = new DockPanel { Margin = new Thickness(2, 2, 2, 2) };
                    labelStrip.Children.Add(slideNumberProbe);
                    DockPanel.SetDock(labelStrip, Dock.Bottom);

                    var thumbnailViewbox = new Viewbox
                    {
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Child = new Grid { Width = 1280, Height = 720 }
                    };

                    var thumbnailButton = new Button
                    {
                        Name = "EmptySlideTile",
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Padding = new Thickness(0),
                        Background = new SolidColorBrush(Color.Parse("#1a1a1a")),
                        BorderBrush = new SolidColorBrush(Color.Parse("#4E4E4E")),
                        BorderThickness = new Thickness(1),
                        Content = plusCircle,
                        Flyout = BuildInsertFlyout(() => 0)
                    };
                    thumbnailButton.Bind(Layoutable.WidthProperty,
                        new Avalonia.Data.Binding("Bounds.Width") { Source = thumbnailViewbox });
                    thumbnailButton.Bind(Layoutable.HeightProperty,
                        new Avalonia.Data.Binding("Bounds.Height") { Source = thumbnailViewbox });

                    var thumbnailGrid = new Grid();
                    thumbnailGrid.Children.Add(thumbnailViewbox);
                    thumbnailGrid.Children.Add(thumbnailButton);

                    var dock = new DockPanel();
                    dock.Children.Add(labelStrip);
                    dock.Children.Add(thumbnailGrid);

                    // Sized by the same panel as the real slide grid, so the tile is a slide-sized cell at
                    // every slider position and window width. Keep in step with ItemSlidesView.axaml.
                    var cell = new Grid { Margin = new Thickness(SlideGridMetrics.ItemMargin) };
                    cell.Children.Add(dock);

                    emptyStatePlaceholder = new JustifiedWrapPanel
                    {
                        AspectRatio = SlideGridMetrics.Aspect,
                        ExtraWidth = SlideGridMetrics.ExtraWidth,
                        ExtraHeight = SlideGridMetrics.ExtraHeight,
                        Spacing = SlideGridMetrics.Spacing,
                        Margin = new Thickness(SlideGridMetrics.ListBoxPadding + SlideGridMetrics.PanelMarginX,
                            SlideGridMetrics.ListBoxPadding),
                        VerticalAlignment = VerticalAlignment.Top
                    };
                    emptyStatePlaceholder.Bind(JustifiedWrapPanel.ItemWidthProperty,
                        new Avalonia.Data.Binding(nameof(AppPreferencesViewModel.SlideThumbnailSizeMultiplier))
                        {
                            Source = Globals.Instance.AppPreferences,
                            Converter = new FuncValueConverter<double, double>(
                                percent => mainViewModel.ItemWidth * percent * 0.01)
                        });
                    emptyStatePlaceholder.Children.Add(cell);

                    dropContainer.Children.Add(emptyStatePlaceholder);
                }

                if (emptyStatePlaceholder != null)
                {
                    emptyStatePlaceholder.IsVisible = isEmpty;
                }

                if (!isEmpty)
                {
                    HideButton();
                }
            }

            dropContainer.AddHandler(InputElement.PointerMovedEvent, PointerMoved);
            dropContainer.AddHandler(InputElement.PointerExitedEvent, PointerExited);

            mediaGroupItemInstance.Slides.CollectionChanged += (_, _) => UpdateEmptyState();
            UpdateEmptyState();
        }
    }
}