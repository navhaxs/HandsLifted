using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media.Imaging;
using HandsLiftedApp.Data.Models.Items;
using HandsLiftedApp.Data.Slides;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.Models.RuntimeData
{
    /// <remarks>
    /// Notifies, because PlaylistInstance observes the live item through this interface (ActiveSlide,
    /// SelectedSlideIndex, Slides). ReactiveUI's generated observation (25+) goes by the declared type.
    /// </remarks>
    public interface IItemInstance : INotifyPropertyChanged
    {
        public PlaylistInstance? ParentPlaylist { get; set; }
        public int SelectedSlideIndex { get; set; }
        public bool IsItemSelected
        {
            get => SelectedSlideIndex != -1;
        }
        public Slide ActiveSlide { get; }
        public ObservableCollection<Slide> Slides { get; }
    }

    public static class IItemInstanceExtension
    {
        public static IItemInstance? GetAsIItemInstance(this Item t)
        {
            if (t is IItemInstance itemInstance)
            {
                return itemInstance;
            }

            return null;
        }
    }
}