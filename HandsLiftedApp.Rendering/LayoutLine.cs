// HandsLiftedApp.Rendering/LayoutLine.cs
namespace HandsLiftedApp.Rendering;

/// <summary>One laid-out line of a text element: left edge X, baseline Y and measured width, in slide pixels.</summary>
public sealed record LayoutLine(string Text, float X, float Baseline, float Width);
