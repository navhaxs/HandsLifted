using System;
using System.Collections.Generic;

namespace HandsLiftedApp.Core.Views;

/// <summary>
/// Geometry shared by ItemSlidesView's slide grid and its empty-state placeholder.
/// ItemMargin must match the ListBoxItem Margin set in ItemSlidesView.axaml; PanelMarginX
/// must match the JustifiedWrapPanel Margin there.
/// </summary>
public static class SlideGridMetrics
{
    /// <summary>Margin around each ListBoxItem.</summary>
    public const double ItemMargin = 2;

    /// <summary>Label row: 14px text + 2px margin top/bottom of the template's bottom DockPanel.</summary>
    public const double LabelStripHeight = 24;

    public const double Spacing = 4;
    public const double PanelMarginX = 4;
    public const double Aspect = 16.0 / 9.0;

    public const double ExtraWidth = 2 * ItemMargin;
    public const double ExtraHeight = LabelStripHeight + 2 * ItemMargin;

    /// <summary>Padding inside the slide grid's ListBox (from its theme).</summary>
    public const double ListBoxPadding = 4;

    /// <summary>Margin (14) + border (1) of the item card around the grid, per side (ItemSlidesView.axaml).</summary>
    public const double CardInsetX = 15;

    /// <summary>Card inset + ListBox padding + panel margin (both sides) + scrollbar width (18).</summary>
    public const double PanelInsetWidth = 2 * CardInsetX + 2 * ListBoxPadding + 2 * PanelMarginX + 18;

    /// <summary>Smallest slot width (DIPs) the slider offers; smaller thumbnails are too small to read.</summary>
    public const double MinSlotWidth = 140;

    /// <summary>Most columns the slider can reach (leaves room for ultrawide monitors).</summary>
    public const int DefaultMaxColumns = 20;

    /// <summary>
    /// Ascending notch multipliers (0-100 scale), one per column count 1..maxColumns. Each notch is the
    /// item width at which the panel (columns = (W + Spacing) / (itemWidth + Spacing)) fits exactly c
    /// columns. Callers pass the panel width (already minus PanelInsetWidth). A column count whose
    /// item width would be under MinSlotWidth gets no notch.
    /// </summary>
    public static double[] ColumnNotches(double availableWidth, double itemWidth, int maxColumns = DefaultMaxColumns)
    {
        var notches = new List<double>();
        for (int c = maxColumns; c >= 1; c--)
        {
            var width = (availableWidth + Spacing) / c - Spacing;
            // Nudge down by a tiny relative epsilon so floating-point rounding at the exact fit
            // can never push the panel's quotient just under c (which would give c-1 columns).
            var notch = width / itemWidth * 100 * (1 - 1e-9);
            if (width < MinSlotWidth) continue;
            if (notches.Count > 0 && Math.Abs(notches[^1] - notch) < 1e-9) continue;
            notches.Add(notch);
        }
        if (notches.Count == 0)
            notches.Add(Math.Max(1, availableWidth) / itemWidth * 100 * (1 - 1e-9));
        return notches.ToArray();
    }

    public static double NearestNotch(double[] notches, double value)
    {
        if (notches.Length == 0) return value;
        var best = notches[0];
        foreach (var n in notches)
            if (Math.Abs(n - value) < Math.Abs(best - value)) best = n;
        return best;
    }
}
