using HandsLiftedApp.Data.Data.Models.Types;
using HandsLiftedApp.Utils;
using ReactiveUI.Reactive;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive.Linq;
using System.Text.RegularExpressions;
using System.Xml.Serialization;

namespace HandsLiftedApp.Data.Models.Items
{
    [XmlRoot("Song", Namespace = Constants.Namespace, IsNullable = false)]
    [Serializable]
    public class SongItem : Item
    {
        public SongItem()
        {
            _isEmpty = this.WhenAnyValue(x => x.Stanzas, x => x.Title,
                    (stanzas, title) => stanzas.Count == 0 && title.Length == 0)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.IsEmpty);
        }

        private Guid _design = Guid.Empty;
        public virtual Guid Design { get => _design; set => this.RaiseAndSetIfChanged(ref _design, value); }

        [XmlIgnore]
        private string _copyright = "";
        public virtual string Copyright { get => _copyright; set => this.RaiseAndSetIfChanged(ref _copyright, value); }

        [XmlIgnore]
        private TrulyObservableCollection<SongStanza> _stanzas = new TrulyObservableCollection<SongStanza>();
        public virtual TrulyObservableCollection<SongStanza> Stanzas
        {
            get => _stanzas;
            set
            {
                this.RaiseAndSetIfChanged(ref _stanzas, value);
            }
        }
        
        private readonly ObservableAsPropertyHelper<bool> _isEmpty;
        public bool IsEmpty
        {
            get => _isEmpty.Value;
        }

        /*
         * Arrangements
         * 
         * a dictionary of arrangements by "Arrangement Id"
         * 
         * e.g.
         * "Standard" : ["Verse 1", "Chorus", "Verse 2", "Chorus", "Verse 3", "Chorus", "Verse 4", "Chorus", "Chorus"]
         * "Special" : ["Verse 1", "Chorus", "Verse 2", "Chorus", "Verse 3", "Chorus", "Chorus"]
         */
        [XmlIgnore]
        private SerializableDictionary<string, List<Guid>> _arrangements = new SerializableDictionary<string, List<Guid>>();
        public virtual SerializableDictionary<string, List<Guid>> Arrangements { get => _arrangements; set => this.RaiseAndSetIfChanged(ref _arrangements, value); }

        private string? _selectedArrangementId;
        public virtual string? SelectedArrangementId { get => _selectedArrangementId; set => this.RaiseAndSetIfChanged(ref _selectedArrangementId, value); }

        private string? _motionBackgroundVideoPath;
        public virtual string? MotionBackgroundVideoPath { get => _motionBackgroundVideoPath; set => this.RaiseAndSetIfChanged(ref _motionBackgroundVideoPath, value); }

        [XmlIgnore]
        private ObservableCollection<Guid> _arrangement = new ObservableCollection<Guid>();

        public virtual ObservableCollection<Guid> Arrangement
        {
            get => _arrangement;
            set => this.RaiseAndSetIfChanged(ref _arrangement, value);
        }

        [XmlIgnore]
        private Boolean _endOnBlankSlide = true;

        public virtual Boolean EndOnBlankSlide { get => _endOnBlankSlide; set => this.RaiseAndSetIfChanged(ref _endOnBlankSlide, value); }

        [XmlIgnore]
        private Boolean _startOnTitleSlide = true;

        public virtual Boolean StartOnTitleSlide { get => _startOnTitleSlide; set => this.RaiseAndSetIfChanged(ref _startOnTitleSlide, value); }

        // Stanzas + Arrangement = _stanzaSlides
        // [XmlIgnore]
        // private TrulyObservableCollection<Slide> _stanzaSlides = new TrulyObservableCollection<Slide>();
        //
        // [XmlIgnore]
        // public TrulyObservableCollection<Slide> StanzaSlides { get => _stanzaSlides; set => this.RaiseAndSetIfChanged(ref _stanzaSlides, value); }

        //private ObservableAsPropertyHelper<ObservableCollection<Slide>> _slides;

        // [XmlIgnore]
        // public override TrulyObservableCollection<Slide> Slides { get => _stanzaSlides; }

        // public void ReplaceWith(SongItem item)
        // {
        //     this.Title = item.Title;
        //     this.Stanzas = item.Stanzas;
        //     this.Copyright = item.Copyright;
        //     this.ResetArrangement();
        // }
    }

    public class SongStanza : ReactiveObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        private string name;
        public string Name
        {
            get => name;
            set => this.RaiseAndSetIfChanged(ref name, value);
        }

        private string lyrics;
        public string Lyrics
        {
            get => lyrics;
            set => this.RaiseAndSetIfChanged(ref lyrics, value);
        }

        private Guid _design = Guid.Empty;
        public Guid Design { get => _design; set => this.RaiseAndSetIfChanged(ref _design, value); }

        private string colour;
        public string Colour
        {
            get
            {
                if (colour != null)
                {
                    return colour;
                }
                else if (Name != null && Name.ToLower().StartsWith("intro"))
                {
                    return "#d5c317";
                }
                else if (Name != null && Name.ToLower().StartsWith("chorus"))
                {
                    return maybeStepDown(ArgbColor.Parse("#ded9fa")).ToString();
                }
                else if (Name != null && Name.ToLower().StartsWith("verse"))
                {
                    return maybeStepDown(ArgbColor.Parse("#d9ecff")).ToString();
                }
                else if (Name != null && Name.ToLower().StartsWith("bridge"))
                {
                    return maybeStepDown(ArgbColor.Parse("#F7D7E3")).ToString();
                }
                else
                {
                    return "#9a93cd";
                }

            }
            set => this.RaiseAndSetIfChanged(ref colour, value);
        }

        private ArgbColor maybeStepDown(ArgbColor c)
        {
            Regex regex = new Regex(@"(\d+)$",
                        RegexOptions.Compiled |
                        RegexOptions.CultureInvariant);

            Match match = regex.Match(Name);
            if (match.Success)
            {
                int verseNumber = Int32.Parse(match.Groups.Values.Last().Value);
                for (int i = 1; i < verseNumber; i++)
                {
                    c = c.Darken(0.04f);
                }

            }
            return c;
        }

        // parameter-less constructor required for serialization
        public SongStanza()
        {
        }

        public SongStanza(Guid id, string Name, string Lyrics)
        {
            this.Id = id;
            this.Name = Name;
            this.Lyrics = Lyrics;
        }
    }
}