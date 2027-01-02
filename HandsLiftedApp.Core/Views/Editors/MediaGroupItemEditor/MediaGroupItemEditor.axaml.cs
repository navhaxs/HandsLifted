using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using HandsLiftedApp.Core.Models.Library;
using HandsLiftedApp.Core.Models.RuntimeData.Items;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Core.Controls;
using HandsLiftedApp.Core.Undo;
using HandsLiftedApp.Core.Utils;
using HandsLiftedApp.Core.Views.Designer;
using HandsLiftedApp.Core.Views.Editors.FreeText;
using HandsLiftedApp.Data.Data.Models.Slides;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;
using HandsLiftedApp.Rendering;
using ReactiveUI.Reactive;
using Serilog;

namespace HandsLiftedApp.Core.Views.Editors.MediaGroupItemEditor
{
    public partial class MediaGroupItemEditor : UserControl
    {
        private static readonly DataFormat<MediaGroupItem.GroupItem> DragDataFormat =
            DataFormat.CreateInProcessFormat<MediaGroupItem.GroupItem>("MediaGroupItemDrag");
        private MediaGroupItem.GroupItem? _dragSourceItem;
        private Point _pointerPressedPoint;
        private PointerPressedEventArgs? _pointerPressedEventArgs;
        private bool _isDragging;
        private int _lastHoveredIndex = -1;
        private bool _dropBefore;
        private Control? _lastAdornerElement;

        public MediaGroupItemEditor()
        {
            InitializeComponent();
            SetupDnd();
            Thumbstrip.SelectionChanged += (_, _) => KeepASlideSelected();
            // Import / Export (a MediaGroupItem file) and GenerateSlides mean nothing for a library slide block,
            // which saves itself: they would only suggest a second, separate way of saving.
            DataContextChanged += (_, _) =>
                LegacyToolbar.IsVisible = DataContext is not Core.Models.RuntimeData.Items.SlideBlockEditingInstance;
        }

        private object? _lastSelected;
        private int _lastSelectedIndex;

        // Removing the shown slide leaves the list with no selection and the editor blank: show its neighbour.
        private void KeepASlideSelected()
        {
            if (Thumbstrip.SelectedIndex >= 0)
            {
                _lastSelected = Thumbstrip.SelectedItem;
                _lastSelectedIndex = Thumbstrip.SelectedIndex;
                return;
            }

            if (_lastSelected == null) return;

            // posted: the list is still changing
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (Thumbstrip.SelectedIndex >= 0 || Thumbstrip.ItemCount == 0) return;

                // still there if it was only moved
                var at = Thumbstrip.Items.IndexOf(_lastSelected);
                SelectItem(at >= 0 ? at : Math.Min(_lastSelectedIndex, Thumbstrip.ItemCount - 1));
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        }

        private void SetupDnd()
        {
            Thumbstrip.AddHandler(PointerPressedEvent, Thumbstrip_PointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
            Thumbstrip.AddHandler(PointerMovedEvent, Thumbstrip_PointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
            Thumbstrip.AddHandler(PointerReleasedEvent, Thumbstrip_PointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
            Thumbstrip.AddHandler(DragDrop.DropEvent, OnThumbstripDrop);
            Thumbstrip.AddHandler(DragDrop.DragOverEvent, OnThumbstripDragOver);
            Thumbstrip.AddHandler(DragDrop.DragLeaveEvent, OnThumbstripDragLeave);
        }

        private static ListBoxItem? FindListBoxItem(Control? control)
        {
            while (control != null)
            {
                if (control is ListBoxItem lbi) return lbi;
                control = control.Parent as Control;
            }
            return null;
        }

        private void Thumbstrip_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(Thumbstrip).Properties.IsLeftButtonPressed) return;

            var lbi = FindListBoxItem(e.Source as Control);
            if (lbi?.DataContext is MediaGroupItem.GroupItem item)
            {
                _pointerPressedPoint = e.GetPosition(Thumbstrip);
                _dragSourceItem = item;
                _pointerPressedEventArgs = e;
                _isDragging = false;
            }
        }

        private async void Thumbstrip_PointerMoved(object? sender, PointerEventArgs e)
        {
            if (_dragSourceItem == null || _isDragging || _pointerPressedEventArgs == null) return;

            var pos = e.GetPosition(Thumbstrip);
            if (Math.Abs(pos.X - _pointerPressedPoint.X) > 6 || Math.Abs(pos.Y - _pointerPressedPoint.Y) > 6)
            {
                var item = _dragSourceItem;
                var pressedArgs = _pointerPressedEventArgs;
                _isDragging = true;
                _dragSourceItem = null;
                _pointerPressedEventArgs = null;

                var data = new DataTransfer();
                data.Add(DataTransferItem.Create(DragDataFormat, item));
                await DragDrop.DoDragDropAsync(pressedArgs, data, DragDropEffects.Move);

                _isDragging = false;
            }
        }

        private void Thumbstrip_PointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            _dragSourceItem = null;
            _pointerPressedEventArgs = null;
        }

        private void CalculateDropTarget(DragEventArgs e)
        {
            var point = e.GetPosition(Thumbstrip);
            var containers = Thumbstrip.GetRealizedContainers().ToList();

            if (!containers.Any())
            {
                _lastHoveredIndex = -1;
                return;
            }

            Control? found = null;
            foreach (var c in containers)
            {
                var p = c.TranslatePoint(new Point(0, 0), Thumbstrip);
                if (p.HasValue && point.X >= p.Value.X && point.X < p.Value.X + c.Bounds.Width)
                {
                    found = c;
                    break;
                }
            }
            found ??= point.X <= 0 ? containers.First() : containers.Last();

            int foundIndex = Thumbstrip.IndexFromContainer(found);
            var itemPos = found.TranslatePoint(new Point(0, 0), Thumbstrip);
            double midX = itemPos.HasValue ? itemPos.Value.X + found.Bounds.Width / 2 : 0;
            _dropBefore = point.X < midX;

            int targetIndex = _dropBefore ? foundIndex : foundIndex + 1;
            if (_lastHoveredIndex != targetIndex)
                ClearAdorner();

            _lastHoveredIndex = targetIndex;
            _lastAdornerElement = found;
        }

        private void ShowDropAdorner()
        {
            if (_lastAdornerElement == null) return;
            var adornerLayer = AdornerLayer.GetAdornerLayer(_lastAdornerElement);
            if (adornerLayer == null) return;

            var indicator = new Border
            {
                BorderThickness = _dropBefore ? new Thickness(2, 0, 0, 0) : new Thickness(0, 0, 2, 0),
                BorderBrush = new SolidColorBrush(Color.Parse("#9a93cd")),
                IsHitTestVisible = false
            };
            adornerLayer.Children.Add(indicator);
            AdornerLayer.SetAdornedElement(indicator, _lastAdornerElement);
        }

        private void ClearAdorner()
        {
            if (_lastAdornerElement == null) return;
            AdornerLayer.GetAdornerLayer(_lastAdornerElement)?.Children.Clear();
            _lastAdornerElement = null;
        }

        private void OnThumbstripDragOver(object? sender, DragEventArgs e)
        {
            if (!e.DataTransfer.Contains(DragDataFormat))
            {
                e.DragEffects = DragDropEffects.None;
                return;
            }
            e.DragEffects = DragDropEffects.Move;
            CalculateDropTarget(e);
            ShowDropAdorner();
        }

        private void OnThumbstripDrop(object? sender, DragEventArgs e)
        {
            if (!e.DataTransfer.Contains(DragDataFormat)) return;

            var draggedItem = e.DataTransfer.TryGetValue(DragDataFormat);
            if (draggedItem == null) return;

            CalculateDropTarget(e);
            ClearAdorner();

            if (DataContext is not MediaGroupItemInstance vm) return;

            int sourceIndex = vm.Items.IndexOf(draggedItem);
            if (sourceIndex < 0 || _lastHoveredIndex < 0) return;

            int targetIndex = _lastHoveredIndex;
            if (targetIndex > sourceIndex) targetIndex--;
            if (sourceIndex == targetIndex) return;

            GroupSlideEdits.Move(vm, sourceIndex, targetIndex, "Move Slide", regenerate: false);
        }

        private void OnThumbstripDragLeave(object? sender, RoutedEventArgs e)
        {
            ClearAdorner();
        }

        /// <summary>Selects the slide at <paramref name="index"/> in this editor's strip (out of range: ignored).</summary>
        public void SelectItem(int index)
        {
            if (index >= 0 && index < Thumbstrip.ItemCount)
            {
                Thumbstrip.SelectedIndex = index;
                Thumbstrip.ScrollIntoView(index);
            }
        }

        /// <summary>
        /// Selects slide <paramref name="index"/> in the group editor hosted by <paramref name="window"/>. The editor is
        /// created by the window's content templates, so wait until they have been applied.
        /// </summary>
        public static void SelectItemIn(Window window, int index)
        {
            if (index < 0) return;
            void TrySelect()
            {
                var editor = window.GetVisualDescendants().OfType<MediaGroupItemEditor>().FirstOrDefault();
                editor?.SelectItem(index);
            }

            TrySelect();
            Avalonia.Threading.Dispatcher.UIThread.Post(TrySelect, Avalonia.Threading.DispatcherPriority.Loaded);
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);

            if (DataContext is MediaGroupItemInstance mediaGroupItemInstance)
            {
                if (mediaGroupItemInstance.Items.Count > 0)
                {
                    Thumbstrip.SelectedIndex = 0;
                }
            }
        }

        private void LoadButton_OnClick(object? sender, RoutedEventArgs e)
        {
            Open();
        }

        private async void Open()
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel == null) return;

            // Start async operation to open the dialog.
            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open File",
                AllowMultiple = false,
                FileTypeFilter = new[] { XmlFileType, FilePickerFileTypes.All }
            });

            var filePath = files.Count > 0 ? files[0].TryGetLocalPath() : null;

            if (filePath == null) return;

            try
            {
                XmlSerializer serializer = new XmlSerializer(typeof(MediaGroupItem));

                using (FileStream stream = new FileStream(filePath, FileMode.Open, FileAccess.Read))
                {
                    var x = serializer.Deserialize(stream);
                    if (x is MediaGroupItem mediaGroupItem)
                    {
                        // var itemInstance = ItemInstanceFactory.ToItemInstance((MediaGroupItem)x, null);
                        if (DataContext is MediaGroupItemInstance mediaGroupItemInstance)
                        {
                            mediaGroupItemInstance.SelectedSlideIndex = 0;
                            mediaGroupItemInstance.Items = mediaGroupItem.Items;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or XmlException or IOException
                                           or UnauthorizedAccessException)
            {
                // InvalidOperationException = XmlSerializer wrapper (wrong root element, bad content, bad encoding).
                Log.Error(ex, "Failed to load slide group file {FilePath}", filePath);
                MessageBus.Current.SendMessage(new MessageWindowViewModel
                {
                    Title = "Couldn't load that file",
                    Content = $"\"{Path.GetFileName(filePath)}\" isn't a valid slide group file. " +
                              "Please choose a slide group XML file that was saved from this editor."
                });
            }
        }

        private static readonly FilePickerFileType XmlFileType = new("XML Document")
        {
            Patterns = new[] { "*.xml" },
            MimeTypes = new[] { "text/xml", "application/xml" }
        };

        private void SaveButton_OnClick(object? sender, RoutedEventArgs e)
        {
            Save();
        }

        private async void Save()
        {
            var topLevel = TopLevel.GetTopLevel(this);
            // Start async operation to open the dialog.
            var files = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save File",
                DefaultExtension = "xml",
                FileTypeChoices = new[] { XmlFileType },
            });

            if (files is null) return;

            if (DataContext is MediaGroupItemInstance mediaGroupItemInstance)
            {
                Item convertMe = HandsLiftedDocXmlSerializer.SerializeItem(mediaGroupItemInstance);
                using (MemoryStream memoryStream = new MemoryStream())
                {
                    XmlSerializer serializer = new XmlSerializer(typeof(MediaGroupItem));
                    serializer.Serialize(memoryStream, convertMe);

                    // serialization was successful - only now do we write to disk
                    await using var stream = await files.OpenWriteAsync();

                    // OpenWriteAsync may not truncate an existing file; stale trailing bytes would corrupt it.
                    stream.SetLength(0);
                    memoryStream.WriteTo(stream);
                }
            }
        }

        private void Duplicate_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is MediaGroupItemInstance mediaGroupItemInstance)
            {
                if (Thumbstrip.SelectedItem is MediaGroupItem.GroupItem selectedItem)
                {
                    var duplicatedSlide = selectedItem.Clone();
                    GroupSlideEdits.Insert(mediaGroupItemInstance, Thumbstrip.SelectedIndex + 1, duplicatedSlide,
                        "Duplicate Slide", regenerate: false);
                }
            }
        }

        // Any layout of any of the playlist's themes, onto the right-clicked slide. In the slide block window the apply
        // is a step of that window's history; in a playlist group's editor, of the slide's own history in this window,
        // like every other edit of its content made here.
        private void SlideMenu_OnOpened(object? sender, RoutedEventArgs e)
        {
            if (sender is not ContextMenu menu) return;
            var parent = menu.Items.OfType<MenuItem>().FirstOrDefault(m => Equals(m.Tag, "ApplyLayout"));
            if (parent == null) return;

            // One menu is shared by every thumbnail: its DataContext is the slide it was opened on. That is only
            // so once it is open; during Opening it is still the previous one's (or null).
            var slide = (menu.DataContext as MediaGroupItem.SlideItem)?.SlideData;
            var blockWindow = TopLevel.GetTopLevel(this) as SlideBlockEditorWindow;
            parent.IsVisible = slide != null && (blockWindow != null || IsPlaylistGroup);
            if (!parent.IsVisible || slide == null) return;

            var themes = Globals.Instance.MainViewModel?.Playlist?.Designs.ToList() ?? new List<BaseSlideTheme>();
            parent.Items.Clear();
            foreach (var theme in ThemePickerItems.GroupOrder.SelectMany(type => themes.Where(t => t.Type == type)))
            {
                parent.Items.Add(ThemeLayoutMenu.Heading(theme.Name));
                foreach (var kind in ThemeLayoutDrafts.KindsOf(theme.Type))
                {
                    var tile = ThemeLayoutMenu.Tile(theme, kind, SlideThemeDesigner.TabHeader(kind));
                    tile.Click += (_, _) =>
                    {
                        if (blockWindow != null) blockWindow.ApplyTheme(theme, kind, new[] { slide });
                        else ApplyToGroupSlide(theme, kind, slide);
                    };
                    parent.Items.Add(tile);
                }
            }

            if (parent.Items.Count == 0)
                parent.Items.Add(new MenuItem { Header = SlideBlockEditorWindow.NoThemes, IsEnabled = false });
        }

        private bool IsPlaylistGroup =>
            DataContext is MediaGroupItemInstance and not SlideBlockItemInstance and not SlideBlockEditingInstance;

        private void ApplyToGroupSlide(BaseSlideTheme theme, ThemeLayoutKind kind, CustomSlide slide)
        {
            if (DataContext is not MediaGroupItemInstance group || TopLevel.GetTopLevel(this) is not { } window) return;
            var item = group.Items.OfType<MediaGroupItem.SlideItem>()
                .FirstOrDefault(i => ReferenceEquals(i.SlideData, slide));
            if (item == null) return;

            // commit what is being typed, so it is part of the "before" state
            foreach (var editor in this.GetVisualDescendants().OfType<CustomSlideEditor>()) editor.EndEditing();
            CustomSlideEditHistories.CommitInlineEdits(new[] { slide });

            if (SlideThemeApplier.FindBody(slide, kind) != null)
            {
                try
                {
                    // pictures are copied before the slide is touched
                    var layout = SlideThemeApply.LocalisedLayout(theme, kind,
                        Globals.Instance.AppPreferences?.MediaLibraryPath);
                    var history = CustomSlideEditHistories.Get(window, slide);
                    var before = SlideSnapshot.Of(slide);
                    using (history.BeginBatch("Apply Theme")) SlideThemeApplier.Apply(slide, layout, kind);
                    if (!before.Equals(SlideSnapshot.Of(slide))) group.NotifySlideContentChanged();
                }
                catch (Exception ex) when (ex is MediaLibraryNotConfiguredException or IOException
                                               or UnauthorizedAccessException)
                {
                    Log.Error(ex, "Could not apply theme {Theme}", theme.Name);
                    MessageBus.Current.SendMessage(new MessageWindowViewModel
                        { Title = "Couldn't apply the theme", Content = ex.Message });
                }
            }

            // show the slide and leave the focus on its thumbnail, so that Ctrl+Z takes this back
            Thumbstrip.SelectedItem = item;
            Thumbstrip.ContainerFromIndex(Thumbstrip.SelectedIndex)?.Focus();
        }

        /// <summary>
        /// Ctrl+Z / Ctrl+Y with the focus on the thumbnails of a playlist group: the shown slide's history, as with the
        /// focus in its editor. (The slide block window has one history and handles these keys itself.)
        /// </summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || !IsPlaylistGroup) return;
            if (TopLevel.GetTopLevel(this) is not { } window || window is SlideBlockEditorWindow) return;
            if (window.FocusManager?.GetFocusedElement() is TextBox) return;
            if (Thumbstrip.SelectedItem is not MediaGroupItem.SlideItem { SlideData: var slide }) return;

            var ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
            var shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
            var alt = (e.KeyModifiers & KeyModifiers.Alt) != 0;
            if (!ctrl || alt) return;

            var undo = e.Key == Key.Z && !shift;
            var redo = e.Key == Key.Y || (e.Key == Key.Z && shift);
            if (!undo && !redo) return;

            e.Handled = true;
            if (this.GetVisualDescendants().OfType<CustomSlideEditor>().Any(x => x.IsGestureOpen)) return;
            var stack = CustomSlideEditHistories.Get(window, slide).Stack;
            if (undo) stack.Undo();
            else stack.Redo();
        }

        private void RemoveItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is MediaGroupItemInstance mediaGroupItemInstance)
            {
                if (Thumbstrip.SelectedItem is MediaGroupItem.GroupItem selectedItem)
                {
                    var removeIndex = mediaGroupItemInstance.Items.IndexOf(selectedItem);
                    if (removeIndex >= 0)
                        GroupSlideEdits.RemoveAt(mediaGroupItemInstance, removeIndex, "Delete Slide", regenerate: false);
                }
            }
        }

        private void AddSlide_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is MediaGroupItemInstance mediaGroupItemInstance)
            {
                GroupSlideEdits.Insert(mediaGroupItemInstance, mediaGroupItemInstance.Items.Count,
                    new MediaGroupItem.SlideItem() { SlideData = new CustomSlide() }, "Add Custom Slide",
                    regenerate: false);
            }
        }

        private void AddMedia_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is MediaGroupItemInstance mediaGroupItemInstance)
            {
                GroupSlideEdits.Insert(mediaGroupItemInstance, mediaGroupItemInstance.Items.Count,
                    new MediaGroupItem.MediaItem() { }, "Add Media", regenerate: false);
            }
        }

        private void MoveUpItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Control { DataContext: MediaGroupItem.SlideItem currentItem })
            {
                if (DataContext is MediaGroupItemInstance mediaGroupItemInstance)
                {
                    var currentItemIndex = mediaGroupItemInstance.Items.IndexOf(currentItem);
                    if (currentItemIndex >= 0)
                        GroupSlideEdits.Move(mediaGroupItemInstance, currentItemIndex,
                            Math.Max(currentItemIndex - 1, 0), "Move Slide", regenerate: false);
                }
            }
        }

        private void MoveDownItem_OnClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Control { DataContext: MediaGroupItem.SlideItem currentItem })
            {
                if (DataContext is MediaGroupItemInstance mediaGroupItemInstance)
                {
                    var currentItemIndex = mediaGroupItemInstance.Items.IndexOf(currentItem);
                    if (currentItemIndex >= 0)
                        GroupSlideEdits.Move(mediaGroupItemInstance, currentItemIndex,
                            Math.Min(currentItemIndex + 1, mediaGroupItemInstance.Items.Count - 1), "Move Slide",
                            regenerate: false);
                }
            }
        }

        private void ApplyButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (DataContext is MediaGroupItemInstance mediaGroupItemInstance)
            {
                mediaGroupItemInstance.GenerateSlides();
            }
        }
    }
}