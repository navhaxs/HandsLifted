namespace HandsLiftedApp.Core.Models.UI
{
    public class LoadPlaylistAction
    {
        public string FilePath { get; set; }
        public bool IsStartupLoad { get; set; } = false;

        /// <summary>Called if the user cancels at the unsaved-changes prompt, so nothing is loaded.</summary>
        public System.Action? OnCancelled { get; set; }
    }
}