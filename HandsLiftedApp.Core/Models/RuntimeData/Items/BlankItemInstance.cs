using System.Collections.ObjectModel;
using System.ComponentModel;
using HandsLiftedApp.Data.Slides;

namespace HandsLiftedApp.Core.Models.RuntimeData.Items
{
    public class BlankItemInstance : IItemInstance
    {
        public BlankItemInstance(PlaylistInstance parentPlaylist)
        {
            ParentPlaylist = parentPlaylist;
        }

        // A blank item never changes, so there is nothing to raise.
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public PlaylistInstance ParentPlaylist { get; set; }
        public int SelectedSlideIndex { get; set; }
        private BlankSlide _blankSlide = new();

        public Slide ActiveSlide
        {
            get => _blankSlide;
        }

        public ObservableCollection<Slide> Slides => new() { _blankSlide };
    }
}