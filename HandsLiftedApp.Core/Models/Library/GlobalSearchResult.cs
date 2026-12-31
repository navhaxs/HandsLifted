namespace HandsLiftedApp.Core.Models.Library
{
    public enum GlobalResultKind { Song, SlideBlock, Image, Video, Pdf, PowerPoint }

    /// <param name="Location">Library label, plus " > sub > folder" for media below the library's root.</param>
    /// <param name="TitleMatch">False for a song matched only on copyright or lyrics.</param>
    public sealed record GlobalSearchResult(
        GlobalResultKind Kind, string Title, string FullPath, string Location, bool TitleMatch);
}
