using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace HandsLiftedApp.Core.Controls;

/// <summary>
/// What a dragged design would do, drawn over its target on the adorner layer. UI thread only.
/// </summary>
public static class DesignDropOverlay
{
    private static readonly Color Accent = Color.Parse("#9a93cd");
    private static readonly Dictionary<Control, Overlay> Showing = new();

    /// <summary>Shows <paramref name="text"/> over <paramref name="target"/>, in place of its last overlay.</summary>
    public static void Show(Control target, string text)
    {
        if (Showing.TryGetValue(target, out var shown))
        {
            if (shown.Text == text && shown.Layer.Children.Contains(shown)) return;
            Clear(target);
        }

        if (AdornerLayer.GetAdornerLayer(target) is not { } layer) return;

        var overlay = new Overlay(text, target, layer);
        // the label may be wider than a narrow target, such as a row of the outline
        AdornerLayer.SetIsClipEnabled(overlay, false);
        layer.Children.Add(overlay);
        AdornerLayer.SetAdornedElement(overlay, target);
        Showing[target] = overlay;
    }

    public static void Clear(Control target)
    {
        if (Showing.Remove(target, out var shown)) shown.Layer.Children.Remove(shown);
    }

    public static void ClearAll()
    {
        foreach (var target in Showing.Keys.ToList()) Clear(target);
    }

    /// <summary>What is showing.</summary>
    internal static IReadOnlyCollection<string> Texts =>
        Showing.Values.Where(o => o.Layer.Children.Contains(o)).Select(o => o.Text).ToList();

    // A tint and outline over the target, and the label in the middle of it at its own size.
    private sealed class Overlay : Panel
    {
        private readonly Control _target;
        private readonly Border _tint;
        private readonly Border _label;

        public Overlay(string text, Control target, AdornerLayer layer)
        {
            Name = "DesignDropOverlay";
            IsHitTestVisible = false;
            _target = target;
            Layer = layer;
            Text = text;

            _tint = new Border
            {
                Background = new SolidColorBrush(Accent, 0.35),
                BorderBrush = new SolidColorBrush(Accent),
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(4),
            };
            _label = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(230, 0x2d, 0x22, 0x4a)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 3),
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 12,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            Children.Add(_tint);
            Children.Add(_label);
        }

        public string Text { get; }

        public AdornerLayer Layer { get; }

        protected override Size MeasureOverride(Size availableSize)
        {
            _tint.Measure(availableSize);
            _label.Measure(Size.Infinity);
            return default;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            // the layer does not clip (for the label), so a tall target's tint is kept to what is on screen
            var visible = VisiblePart(finalSize);
            _tint.Arrange(visible);

            var label = _label.DesiredSize;
            // the layer's own bounds may be empty: what is on screen is the window
            var window = TopLevel.GetTopLevel(_target);
            var origin = (window == null ? null : _target.TranslatePoint(default, window)) ?? default;
            // centred, but never off the left of the window, nor out of sight on a tall target
            var x = Math.Max((finalSize.Width - label.Width) / 2, -origin.X);
            var y = visible.Center.Y - label.Height / 2;
            _label.Arrange(new Rect(new Point(x, y), label));
            return finalSize;
        }

        // The part of the target not cut off by a scroll view or the window, in its own coordinates.
        private Rect VisiblePart(Size size)
        {
            var visible = new Rect(size);
            foreach (var ancestor in _target.GetVisualAncestors())
            {
                if (ancestor is not TopLevel && !ancestor.ClipToBounds) continue;
                var bounds = ancestor is TopLevel window ? window.ClientSize : ancestor.Bounds.Size;
                if (ancestor.TransformToVisual(_target) is { } transform)
                    visible = visible.Intersect(new Rect(bounds).TransformToAABB(transform));
            }

            return visible;
        }
    }
}
