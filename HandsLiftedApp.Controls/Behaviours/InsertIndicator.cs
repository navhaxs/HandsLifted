using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace HandsLiftedApp.Behaviours
{
    /// <summary>
    /// The "drop here" line shown between two items of an <see cref="ItemsControl"/> while dragging.
    /// Shared by item reordering (<see cref="DragControlBehavior"/>) and file drops (PlaylistOutlineView).
    /// </summary>
    public static class InsertIndicator
    {
        private static readonly IBrush LineBrush = new SolidColorBrush(Color.Parse("#9a93cd"));

        /// <summary>
        /// Picks the item to adorn, and which of its edges to draw, for a pointer over <paramref name="hovered"/>.
        /// The bottom half of item A and the top half of item B are the same gap, so a bottom-half hover is
        /// drawn as the top edge of B. Both halves then show the identical line at the identical spot (an
        /// inside-edge line on A vs on B is ~4px apart and visibly jumps). The gap after the last item has no B,
        /// so it keeps the bottom edge of the last item.
        /// </summary>
        /// <param name="isUpper">Pointer is in the top half of <paramref name="hovered"/>.</param>
        /// <param name="skip">An item never to adorn (the item being dragged, which is translated).</param>
        public static (Control Element, bool BottomEdge) Resolve(
            ItemsControl list, Control hovered, bool isUpper, Control? skip = null)
        {
            if (!isUpper
                && list.ContainerFromIndex(list.IndexFromContainer(hovered) + 1) is Control next
                && next != skip)
            {
                return (next, false);
            }

            return (hovered, !isUpper);
        }

        /// <summary>Adds the line to <paramref name="element"/>'s adorner layer, if it has one.</summary>
        public static void Show(Control element, bool bottomEdge, CornerRadius cornerRadius = default)
        {
            var adornerLayer = AdornerLayer.GetAdornerLayer(element);
            if (adornerLayer == null)
                return;

            var line = new Border
            {
                CornerRadius = cornerRadius,
                BorderThickness = bottomEdge ? new Thickness(0, 0, 0, 2) : new Thickness(0, 2, 0, 0), // L T R B
                BorderBrush = LineBrush,
                IsHitTestVisible = false
            };
            adornerLayer.Children.Add(line);
            AdornerLayer.SetAdornedElement(line, element);
        }
    }
}
