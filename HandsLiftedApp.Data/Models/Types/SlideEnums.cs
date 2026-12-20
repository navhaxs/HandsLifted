namespace HandsLiftedApp.Data.Data.Models.Types
{
    // UI-free copies of the Avalonia enums the data models used. Member names AND numeric values match Avalonia's exactly
    // (XmlSerializer writes names, Newtonsoft writes numbers), and the first of equal-valued members is the one written
    // (600 -> DemiBold), so existing files and app state are read and written unchanged.

    /// <summary>OpenType weight; same members as <c>Avalonia.Media.FontWeight</c>.</summary>
    public enum SlideFontWeight
    {
        Thin = 100,
        ExtraLight = 200,
        UltraLight = 200,
        Light = 300,
        SemiLight = 350,
        Normal = 400,
        Regular = 400,
        Medium = 500,
        DemiBold = 600,
        SemiBold = 600,
        Bold = 700,
        ExtraBold = 800,
        UltraBold = 800,
        Black = 900,
        Heavy = 900,
        Solid = 900,
        ExtraBlack = 950,
        UltraBlack = 950,
    }

    /// <summary>Same members as <c>Avalonia.Media.FontStyle</c>.</summary>
    public enum SlideFontStyle
    {
        Normal = 0,
        Italic = 1,
        Oblique = 2,
    }

    /// <summary>Same members as <c>Avalonia.Media.TextAlignment</c>.</summary>
    public enum SlideTextAlignment
    {
        Left = 0,
        Center = 1,
        Right = 2,
        Start = 3,
        End = 4,
        DetectFromContent = 5,
        Justify = 6,
    }

    /// <summary>Same members as <c>Avalonia.Layout.VerticalAlignment</c>.</summary>
    public enum SlideVerticalAlignment
    {
        Stretch = 0,
        Top = 1,
        Center = 2,
        Bottom = 3,
    }
}
