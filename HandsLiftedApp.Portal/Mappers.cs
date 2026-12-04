using System.Collections.ObjectModel;
using HandsLiftedApp.Data;
using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.SlideTheme;

namespace HandsLiftedApp.Portal;

/// <summary>
/// Turns a machine-specific media path (as the Data models store it) into a <see cref="MediaRef"/> and back. The default keeps
/// the path as the ref's name (kind Local), so a round trip is lossless; the media store (phase 2 task 5) supplies the real
/// mapping to Drive / server files.
/// </summary>
public sealed class MediaPathMap
{
    public Func<string, MediaRef> ToRef { get; init; } = path => new MediaRef(MediaKind.Local, path);
    public Func<MediaRef, string?> ToPath { get; init; } = media => media.Name;

    public static MediaPathMap Default { get; } = new();

    internal MediaRef? Ref(string? path) => string.IsNullOrWhiteSpace(path) ? null : ToRef(path);
    internal string? Path(MediaRef? media) => media == null ? null : ToPath(media);
}

internal static class ColourText
{
    /// <summary>Always <c>#aarrggbb</c> (the Data type prints some colours by name; the wire must not).</summary>
    public static string ToHex(ArgbColor c) => "#" + c.ToUInt32().ToString("x8");

    public static ArgbColor Parse(string text) => ArgbColor.Parse(text);
}

public static class ThemeMapper
{
    /// <summary>The persisted (<c>[DataMember]</c>) members of <see cref="BaseSlideTheme"/> that the contract carries. A test fails
    /// when the model gains a persisted member that is not listed here (add it to <see cref="ThemeRecord"/> and the mapper too).</summary>
    public static readonly IReadOnlySet<string> MappedMembers = new HashSet<string>
    {
        nameof(BaseSlideTheme.Id), nameof(BaseSlideTheme.Name), nameof(BaseSlideTheme.Type), nameof(BaseSlideTheme.BackgroundMode),
        nameof(BaseSlideTheme.FontFamily), nameof(BaseSlideTheme.FontWeight), nameof(BaseSlideTheme.FontStyle),
        nameof(BaseSlideTheme.TextColour), nameof(BaseSlideTheme.TextAlignment), nameof(BaseSlideTheme.TitleTextAlignment),
        nameof(BaseSlideTheme.CopyrightTextAlignment), nameof(BaseSlideTheme.TitleVerticalAlignment),
        nameof(BaseSlideTheme.BackgroundColour), nameof(BaseSlideTheme.FontSize), nameof(BaseSlideTheme.TitleFontSize),
        nameof(BaseSlideTheme.CopyrightFontSize), nameof(BaseSlideTheme.LineHeightEm), nameof(BaseSlideTheme.AutofitEnabled),
        nameof(BaseSlideTheme.AutofitMinFontSizeRatio), nameof(BaseSlideTheme.ScriptureMaxShrinkRatio),
        nameof(BaseSlideTheme.BackgroundGraphicFilePath), nameof(BaseSlideTheme.BackgroundOpacity),
        nameof(BaseSlideTheme.MotionBackgroundSpeed), nameof(BaseSlideTheme.DefaultMotionBackgroundVideoPath),
        nameof(BaseSlideTheme.DropShadowEnabled), nameof(BaseSlideTheme.DropShadowOffsetX), nameof(BaseSlideTheme.DropShadowOffsetY),
        nameof(BaseSlideTheme.DropShadowBlurRadius), nameof(BaseSlideTheme.DropShadowColour),
    };

    public static ThemeRecord ToRecord(BaseSlideTheme t, int version, DateTimeOffset updatedAt, bool deleted = false, MediaPathMap? media = null)
    {
        media ??= MediaPathMap.Default;
        return new ThemeRecord(
            new RecordMeta(t.Id, version, updatedAt, deleted),
            t.Name, t.Type, t.BackgroundMode,
            t.FontFamilyAsText, (int)(SlideFontWeight)t.FontWeight, t.FontStyle,
            ColourText.ToHex(t.TextArgb), t.TextAlignment, t.TitleTextAlignment, t.CopyrightTextAlignment, t.TitleVerticalAlignment,
            ColourText.ToHex(t.BackgroundArgb), t.FontSize, t.TitleFontSize, t.CopyrightFontSize, t.LineHeightEm,
            t.AutofitEnabled, t.AutofitMinFontSizeRatio, t.ScriptureMaxShrinkRatio,
            media.Ref(t.BackgroundGraphicFilePath), t.BackgroundOpacity, t.MotionBackgroundSpeed,
            media.Ref(t.DefaultMotionBackgroundVideoPath),
            t.DropShadowEnabled, t.DropShadowOffsetX, t.DropShadowOffsetY, t.DropShadowBlurRadius, ColourText.ToHex(t.DropShadowArgb));
    }

    public static BaseSlideTheme ToTheme(ThemeRecord r, MediaPathMap? media = null)
    {
        media ??= MediaPathMap.Default;
        return new BaseSlideTheme
        {
            Id = r.Meta.Id,
            Name = r.Name,
            Type = r.Type,
            BackgroundMode = r.BackgroundMode,
            FontFamilyAsText = r.FontFamily,
            FontWeight = (XmlFontWeight)(SlideFontWeight)r.FontWeight,
            FontStyle = r.FontStyle,
            TextArgb = ColourText.Parse(r.TextColour),
            TextAlignment = r.TextAlignment,
            TitleTextAlignment = r.TitleTextAlignment,
            CopyrightTextAlignment = r.CopyrightTextAlignment,
            TitleVerticalAlignment = r.TitleVerticalAlignment,
            BackgroundArgb = ColourText.Parse(r.BackgroundColour),
            FontSize = r.FontSize,
            TitleFontSize = r.TitleFontSize,
            CopyrightFontSize = r.CopyrightFontSize,
            LineHeightEm = r.LineHeightEm,
            AutofitEnabled = r.AutofitEnabled,
            AutofitMinFontSizeRatio = r.AutofitMinFontSizeRatio,
            ScriptureMaxShrinkRatio = r.ScriptureMaxShrinkRatio,
            BackgroundGraphicFilePath = media.Path(r.BackgroundGraphic),
            BackgroundOpacity = r.BackgroundOpacity,
            MotionBackgroundSpeed = r.MotionBackgroundSpeed,
            DefaultMotionBackgroundVideoPath = media.Path(r.DefaultMotionBackground),
            DropShadowEnabled = r.DropShadowEnabled,
            DropShadowOffsetX = r.DropShadowOffsetX,
            DropShadowOffsetY = r.DropShadowOffsetY,
            DropShadowBlurRadius = r.DropShadowBlurRadius,
            DropShadowArgb = ColourText.Parse(r.DropShadowColour),
        };
    }
}

public static class SongMapper
{
    /// <summary>Persisted members of <see cref="SongItem"/> (and its <see cref="Item"/> base) that the contract carries; see
    /// <see cref="ThemeMapper.MappedMembers"/>.</summary>
    public static readonly IReadOnlySet<string> MappedMembers = new HashSet<string>
    {
        nameof(SongItem.UUID), nameof(SongItem.Title), nameof(SongItem.SlideTransitionDurationMs), nameof(SongItem.Design),
        nameof(SongItem.Copyright), nameof(SongItem.Stanzas), nameof(SongItem.Arrangements), nameof(SongItem.SelectedArrangementId),
        nameof(SongItem.MotionBackgroundVideoPath), nameof(SongItem.Arrangement), nameof(SongItem.EndOnBlankSlide),
        nameof(SongItem.StartOnTitleSlide),
    };

    public static SongRecord ToRecord(SongItem s, int version, DateTimeOffset updatedAt, bool deleted = false, MediaPathMap? media = null)
    {
        media ??= MediaPathMap.Default;
        var arrangements = s.Arrangements.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<Guid>)kv.Value.ToList());
        return new SongRecord(
            new RecordMeta(s.UUID, version, updatedAt, deleted),
            s.Title, s.Copyright, s.Design,
            s.Stanzas.Select(st => new StanzaRecord(st.Id, st.Name ?? "", st.Lyrics ?? "", st.Design, st.Colour)).ToList(),
            arrangements, s.SelectedArrangementId, s.Arrangement.ToList(),
            s.StartOnTitleSlide, s.EndOnBlankSlide,
            media.Ref(s.MotionBackgroundVideoPath), s.SlideTransitionDurationMs);
    }

    public static SongItem ToSong(SongRecord r, MediaPathMap? media = null)
    {
        media ??= MediaPathMap.Default;
        var song = new SongItem
        {
            UUID = r.Meta.Id,
            Title = r.Title,
            Copyright = r.Copyright,
            Design = r.ThemeId,
            SelectedArrangementId = r.SelectedArrangementId,
            StartOnTitleSlide = r.StartOnTitleSlide,
            EndOnBlankSlide = r.EndOnBlankSlide,
            MotionBackgroundVideoPath = media.Path(r.MotionBackground),
            SlideTransitionDurationMs = r.SlideTransitionDurationMs,
        };
        foreach (var st in r.Stanzas)
            song.Stanzas.Add(new SongStanza(st.Id, st.Name, st.Lyrics) { Design = st.ThemeId, Colour = st.Colour });
        foreach (var kv in r.Arrangements)
            song.Arrangements[kv.Key] = kv.Value.ToList();
        song.Arrangement = new ObservableCollection<Guid>(r.Arrangement);
        return song;
    }
}
