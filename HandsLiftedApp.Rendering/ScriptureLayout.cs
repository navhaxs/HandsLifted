// HandsLiftedApp.Rendering/ScriptureLayout.cs
using System.Collections.Generic;

namespace HandsLiftedApp.Rendering;

/// <summary>A run of text within a scripture line; superscript runs are verse numbers.</summary>
public readonly record struct ScriptureParagraphRun(string Text, bool IsSuperscript);

/// <summary>One pre-wrapped display line of a scripture slide.</summary>
public readonly record struct ScriptureParagraphLine(IReadOnlyList<ScriptureParagraphRun> Runs, bool IsHeader);

/// <summary>Canvas geometry shared by scripture pagination (in Core) and the scripture spec builder.</summary>
public static class ScriptureLayoutConstants
{
    public const int CanvasWidth = 1920;
    public const int CanvasHeight = 1080;
    public const float HorizontalMargin = 80f;
    public const float VerticalMargin = 80f;
    public const float HeaderFontSizeRatio = 1.3f;
    public const float SuperscriptFontSizeRatio = 0.6f;
    public const float SuperscriptBaselineOffsetRatio = 0.35f;
    public const float HeaderSpacingBelow = 20f;
}
