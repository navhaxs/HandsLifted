using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.SlideTheme;

namespace HandsLiftedApp.Portal;

/// <summary>One lyric block of a song. <see cref="ThemeId"/> is the stanza's own theme override (empty = the song's theme);
/// <see cref="Colour"/> is the editor's stanza colour as <c>#aarrggbb</c>.</summary>
public sealed record StanzaRecord(Guid Id, string Name, string Lyrics, Guid ThemeId, string Colour);

/// <summary>
/// A song in the library. <see cref="Meta"/>.Id is the song's UUID (<c>SongItem.UUID</c>). <see cref="ThemeId"/> is the
/// theme chosen for the song (<c>SongItem.Design</c>; empty = use the default song theme). The motion background is a
/// <see cref="MediaRef"/>, never a machine-specific path.
/// </summary>
public sealed record SongRecord(
    RecordMeta Meta,
    string Title,
    string Copyright,
    Guid ThemeId,
    IReadOnlyList<StanzaRecord> Stanzas,
    IReadOnlyDictionary<string, IReadOnlyList<Guid>> Arrangements,
    string? SelectedArrangementId,
    IReadOnlyList<Guid> Arrangement,
    bool StartOnTitleSlide,
    bool EndOnBlankSlide,
    MediaRef? MotionBackground,
    double? SlideTransitionDurationMs,
    int SchemaVersion = 1);

/// <summary>
/// A slide theme. Colours are <c>#aarrggbb</c>; <see cref="FontWeight"/> is the numeric weight (100-950), since several
/// named weights share a number. <see cref="Meta"/>.Id is the theme's id (<c>BaseSlideTheme.Id</c>). Derived values
/// (<c>LineHeight</c>, <c>Calculated*</c>, the <c>*Argb</c> aliases) are not part of the contract.
/// </summary>
public sealed record ThemeRecord(
    RecordMeta Meta,
    string Name,
    SlideThemeType Type,
    ThemeBackgroundMode BackgroundMode,
    string FontFamily,
    int FontWeight,
    SlideFontStyle FontStyle,
    string TextColour,
    SlideTextAlignment TextAlignment,
    SlideTextAlignment TitleTextAlignment,
    SlideTextAlignment CopyrightTextAlignment,
    SlideVerticalAlignment TitleVerticalAlignment,
    string BackgroundColour,
    int FontSize,
    int TitleFontSize,
    int CopyrightFontSize,
    decimal LineHeightEm,
    bool AutofitEnabled,
    decimal AutofitMinFontSizeRatio,
    decimal ScriptureMaxShrinkRatio,
    MediaRef? BackgroundGraphic,
    int BackgroundOpacity,
    double MotionBackgroundSpeed,
    MediaRef? DefaultMotionBackground,
    bool DropShadowEnabled,
    decimal DropShadowOffsetX,
    decimal DropShadowOffsetY,
    decimal DropShadowBlurRadius,
    string DropShadowColour,
    int SchemaVersion = 1);
