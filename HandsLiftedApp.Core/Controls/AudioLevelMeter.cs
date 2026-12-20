using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HandsLiftedApp.Core.Audio;

namespace HandsLiftedApp.Core.Controls;

/// <summary>
/// Stereo level meter: two horizontal bars (L above R) on a -60..0 dB scale, green below -18 dB, yellow up to
/// -6 dB, red above, with a thin peak tick per channel. Draws only; levels come from the bound view model
/// (see <see cref="AudioLevelMeterModel"/>).
/// </summary>
public class AudioLevelMeter : Control
{
    public static readonly StyledProperty<double> LevelLProperty =
        AvaloniaProperty.Register<AudioLevelMeter, double>(nameof(LevelL), AudioLevelMeterModel.FloorDb);

    public static readonly StyledProperty<double> LevelRProperty =
        AvaloniaProperty.Register<AudioLevelMeter, double>(nameof(LevelR), AudioLevelMeterModel.FloorDb);

    public static readonly StyledProperty<double> PeakLProperty =
        AvaloniaProperty.Register<AudioLevelMeter, double>(nameof(PeakL), AudioLevelMeterModel.FloorDb);

    public static readonly StyledProperty<double> PeakRProperty =
        AvaloniaProperty.Register<AudioLevelMeter, double>(nameof(PeakR), AudioLevelMeterModel.FloorDb);

    private const double BarHeight = 7;
    private const double BarGap = 2;
    private const double TotalHeight = 18;
    private const double DefaultWidth = 120;
    private const double YellowFromDb = -18;
    private const double RedFromDb = -6;

    private static readonly IBrush TrackBrush = new SolidColorBrush(Color.Parse("#2a2a2a"));
    private static readonly IBrush GreenBrush = new SolidColorBrush(Color.Parse("#3fb950"));
    private static readonly IBrush YellowBrush = new SolidColorBrush(Color.Parse("#d9a400"));
    private static readonly IBrush RedBrush = new SolidColorBrush(Color.Parse("#e5484d"));
    private static readonly IBrush PeakBrush = new SolidColorBrush(Color.Parse("#e6e6e6"));

    static AudioLevelMeter()
    {
        AffectsRender<AudioLevelMeter>(LevelLProperty, LevelRProperty, PeakLProperty, PeakRProperty);
    }

    public double LevelL { get => GetValue(LevelLProperty); set => SetValue(LevelLProperty, value); }
    public double LevelR { get => GetValue(LevelRProperty); set => SetValue(LevelRProperty, value); }
    public double PeakL { get => GetValue(PeakLProperty); set => SetValue(PeakLProperty, value); }
    public double PeakR { get => GetValue(PeakRProperty); set => SetValue(PeakRProperty, value); }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? DefaultWidth : availableSize.Width, TotalHeight);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var width = Bounds.Width;
        DrawBar(context, width, 0, LevelL, PeakL);
        DrawBar(context, width, BarHeight + BarGap, LevelR, PeakR);
    }

    private static double Clamp(double db) =>
        double.IsNaN(db) ? AudioLevelMeterModel.FloorDb
            : Math.Clamp(db, AudioLevelMeterModel.FloorDb, AudioLevelMeterModel.CeilingDb);

    private static double XFor(double db, double width) =>
        (Clamp(db) - AudioLevelMeterModel.FloorDb) / (AudioLevelMeterModel.CeilingDb - AudioLevelMeterModel.FloorDb) * width;

    private static void DrawBar(DrawingContext context, double width, double top, double levelDb, double peakDb)
    {
        context.FillRectangle(TrackBrush, new Rect(0, top, width, BarHeight));

        var x = XFor(levelDb, width);
        var xYellow = XFor(YellowFromDb, width);
        var xRed = XFor(RedFromDb, width);
        FillSegment(context, GreenBrush, 0, Math.Min(x, xYellow), top);
        FillSegment(context, YellowBrush, xYellow, Math.Min(x, xRed), top);
        FillSegment(context, RedBrush, xRed, x, top);

        if (Clamp(peakDb) > AudioLevelMeterModel.FloorDb + 0.5)
        {
            var px = XFor(peakDb, width);
            context.FillRectangle(PeakBrush, new Rect(Math.Max(0, px - 1), top, 2, BarHeight));
        }
    }

    private static void FillSegment(DrawingContext context, IBrush brush, double from, double to, double top)
    {
        if (to > from) context.FillRectangle(brush, new Rect(from, top, to - from, BarHeight));
    }
}
