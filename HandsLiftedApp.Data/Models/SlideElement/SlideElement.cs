using System;
using System.ComponentModel;
using System.IO;
using System.Reactive.Linq;
using System.Runtime.Serialization;
using System.Xml.Serialization;
using HandsLiftedApp.Data.Data.Models.Types;
using TextAlignment = HandsLiftedApp.Data.Data.Models.Types.SlideTextAlignment;
using VerticalAlignment = HandsLiftedApp.Data.Data.Models.Types.SlideVerticalAlignment;
using FontWeight = HandsLiftedApp.Data.Data.Models.Types.SlideFontWeight;
using Newtonsoft.Json;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Data.Models.SlideElement
{
    [XmlRoot(Namespace = Constants.Namespace)]
    [XmlInclude(typeof(TextElement))]
    [XmlInclude(typeof(ImageElement))]
    public abstract class SlideElement : ReactiveObject
    {
        // might need id

        private int _x;
        public int X { get => _x; set => this.RaiseAndSetIfChanged(ref _x, value); }
        
        private int _y;
        public int Y { get => _y; set => this.RaiseAndSetIfChanged(ref _y, value); }

        private int _width = 100;
        public int Width { get => _width; set => this.RaiseAndSetIfChanged(ref _width, value); }
        private int _height = 100;
        public int Height { get => _height; set => this.RaiseAndSetIfChanged(ref _height, value); }

        private bool _fromTheme;

        /// <summary>Added by "Apply theme": the next apply replaces it.</summary>
        [DefaultValue(false)]
        public bool FromTheme { get => _fromTheme; set => this.RaiseAndSetIfChanged(ref _fromTheme, value); }
    }

    /// <summary>Which theme placeholder a text box is. A slide or layout has at most one box per role.</summary>
    public enum TextRole { None, Body, Title, Copyright, Header }

    [XmlRoot(Namespace = Constants.Namespace)]
    public class TextElement : SlideElement
    {
        private string _text = "";

        public TextElement()
        {
            _calculatedLineHeight = this.WhenAnyValue(x => x.FontSize, x => x.LineHeightEm,
                    (fontSize, lineHeightEm) => { return (int)(fontSize * lineHeightEm); })
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.LineHeight);
            
            _calculatedTextAlignmentLeft = this.WhenAnyValue(x => x.TextAlignment,
                    (textAlignment) => textAlignment == TextAlignment.Left)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.CalculatedTextAlignmentLeft);
            
            _calculatedTextAlignmentCenter = this.WhenAnyValue(x => x.TextAlignment,
                    (textAlignment) => textAlignment == TextAlignment.Center)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.CalculatedTextAlignmentCenter);
            
            _calculatedTextAlignmentRight = this.WhenAnyValue(x => x.TextAlignment,
                    (textAlignment) => textAlignment == TextAlignment.Right)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.CalculatedTextAlignmentRight);
            
            _calculatedTextAlignmentJustify = this.WhenAnyValue(x => x.TextAlignment,
                    (textAlignment) => textAlignment == TextAlignment.Justify)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.CalculatedTextAlignmentJustify); 
            
            _calculatedVerticalAlignmentTop = this.WhenAnyValue(x => x.VerticalAlignment,
                    (a) => a == VerticalAlignment.Top)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.CalculatedVerticalAlignmentTop);

            _calculatedVerticalAlignmentCenter = this.WhenAnyValue(x => x.VerticalAlignment,
                    (a) => a == VerticalAlignment.Center)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.CalculatedVerticalAlignmentCenter);

            _calculatedVerticalAlignmentBottom = this.WhenAnyValue(x => x.VerticalAlignment,
                    (textAlignment) => textAlignment == VerticalAlignment.Bottom)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.CalculatedVerticalAlignmentBottom);

            _calculatedVerticalAlignmentStretch = this.WhenAnyValue(x => x.VerticalAlignment,
                    (textAlignment) => textAlignment == VerticalAlignment.Stretch)
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .ToProperty(this, x => x.CalculatedVerticalAlignmentStretch);
        }

        public string Text { get => _text; set => this.RaiseAndSetIfChanged(ref _text, value); }
        
        [DataMember]
        public XmlFontFamily FontFamily = new();
        
        [XmlIgnore]
        public string FontFamilyAsText
        {
            get => (string)FontFamily;
            set
            {
                FontFamily = value;
                // the field above doesn't notify by itself; watchers (undo history) rely on this
                this.RaisePropertyChanged();
            }
        }

        private FontWeight _fontWeight = FontWeight.Normal;

        [DataMember]
        public FontWeight FontWeight
        {
            get => _fontWeight;
            set
            {
                if (_fontWeight == value) return;
                this.RaiseAndSetIfChanged(ref _fontWeight, value);
                // IsBold is derived from FontWeight; also covers undo writing FontWeight directly
                this.RaisePropertyChanged(nameof(IsBold));
            }
        }

        [XmlIgnore]
        public bool IsBold
        {
            get => _fontWeight == FontWeight.Bold;
            set => FontWeight = value ? FontWeight.Bold : FontWeight.Normal;
        }

        private bool _italic;
        public bool Italic { get => _italic; set => this.RaiseAndSetIfChanged(ref _italic, value); }

        private bool _underline;
        public bool Underline { get => _underline; set => this.RaiseAndSetIfChanged(ref _underline, value); }

        private int _fontSize = 90;
        public int FontSize { get => _fontSize; set => this.RaiseAndSetIfChanged(ref _fontSize, value); }

        private TextAlignment _textAlignment = TextAlignment.Center;
        public TextAlignment TextAlignment { get => _textAlignment; set => this.RaiseAndSetIfChanged(ref _textAlignment, value); }
        
        private VerticalAlignment _verticalAlignment = VerticalAlignment.Center;
        public VerticalAlignment VerticalAlignment { get => _verticalAlignment; set => this.RaiseAndSetIfChanged(ref _verticalAlignment, value); }
        
        [DataMember]
        public XmlColor ForegroundColour = ArgbColor.White;

        [XmlIgnore]
        public ArgbColor ForegroundArgb
        {
            get => ForegroundColour;
            set => this.RaiseAndSetIfChanged(ref ForegroundColour, value);
        }

        [DataMember]
        public XmlColor BackgroundColour = ArgbColor.Parse("#4d347f");

        [XmlIgnore]
        public ArgbColor BackgroundArgb
        {
            get => BackgroundColour;
            set => this.RaiseAndSetIfChanged(ref BackgroundColour, value);
        }

        private TextRole _role;
        public TextRole Role { get => _role; set => this.RaiseAndSetIfChanged(ref _role, value); }

        private bool _shadowEnabled;
        public bool ShadowEnabled { get => _shadowEnabled; set => this.RaiseAndSetIfChanged(ref _shadowEnabled, value); }

        private decimal _shadowOffsetX;
        public decimal ShadowOffsetX { get => _shadowOffsetX; set => this.RaiseAndSetIfChanged(ref _shadowOffsetX, value); }

        private decimal _shadowOffsetY = 8M;
        public decimal ShadowOffsetY { get => _shadowOffsetY; set => this.RaiseAndSetIfChanged(ref _shadowOffsetY, value); }

        private decimal _shadowBlurRadius = 20M;
        public decimal ShadowBlurRadius { get => _shadowBlurRadius; set => this.RaiseAndSetIfChanged(ref _shadowBlurRadius, value); }

        [DataMember]
        public XmlColor ShadowColour = ArgbColor.Black;

        [XmlIgnore]
        public ArgbColor ShadowArgb
        {
            get => ShadowColour;
            set => this.RaiseAndSetIfChanged(ref ShadowColour, value);
        }

        private bool _autofitEnabled;
        public bool AutofitEnabled { get => _autofitEnabled; set => this.RaiseAndSetIfChanged(ref _autofitEnabled, value); }

        private decimal _autofitMinFontSizeRatio = 0.5M;
        public decimal AutofitMinFontSizeRatio { get => _autofitMinFontSizeRatio; set => this.RaiseAndSetIfChanged(ref _autofitMinFontSizeRatio, value); }

        private readonly ObservableAsPropertyHelper<bool> _calculatedTextAlignmentLeft;
        private readonly ObservableAsPropertyHelper<bool> _calculatedTextAlignmentCenter;
        private readonly ObservableAsPropertyHelper<bool> _calculatedTextAlignmentRight;
        private readonly ObservableAsPropertyHelper<bool> _calculatedTextAlignmentJustify;

        private readonly ObservableAsPropertyHelper<bool> _calculatedVerticalAlignmentTop;
        private readonly ObservableAsPropertyHelper<bool> _calculatedVerticalAlignmentCenter;
        private readonly ObservableAsPropertyHelper<bool> _calculatedVerticalAlignmentBottom;
        private readonly ObservableAsPropertyHelper<bool> _calculatedVerticalAlignmentStretch;
        
        [XmlIgnore]
        public bool CalculatedTextAlignmentLeft
        {
            get => _calculatedTextAlignmentLeft.Value;
            set { if (value) TextAlignment = TextAlignment.Left; }
        }

        [XmlIgnore]
        public bool CalculatedTextAlignmentCenter
        {
            get => _calculatedTextAlignmentCenter.Value;
            set { if (value) TextAlignment = TextAlignment.Center; }
        }
        [XmlIgnore]
        public bool CalculatedTextAlignmentRight
        {
            get => _calculatedTextAlignmentRight.Value;
            set { if (value) TextAlignment = TextAlignment.Right; }
        }
        [XmlIgnore]
        public bool CalculatedTextAlignmentJustify
        {
            get => _calculatedTextAlignmentJustify.Value;
            set { if (value) TextAlignment = TextAlignment.Justify; }
        }
        
        [XmlIgnore]
        public bool CalculatedVerticalAlignmentTop
        {
            get => _calculatedVerticalAlignmentTop.Value;
            set { if (value) VerticalAlignment = VerticalAlignment.Top; }
        }

        [XmlIgnore]
        public bool CalculatedVerticalAlignmentCenter
        {
            get => _calculatedVerticalAlignmentCenter.Value;
            set { if (value) VerticalAlignment = VerticalAlignment.Center; }
        }
        [XmlIgnore]
        public bool CalculatedVerticalAlignmentBottom
        {
            get => _calculatedVerticalAlignmentBottom.Value;
            set { if (value) VerticalAlignment = VerticalAlignment.Bottom; }
        }
        [XmlIgnore]
        public bool CalculatedVerticalAlignmentStretch
        {
            get => _calculatedVerticalAlignmentStretch.Value;
            set { if (value) VerticalAlignment = VerticalAlignment.Stretch; }
        }
        
        private readonly ObservableAsPropertyHelper<int> _calculatedLineHeight;

        public int LineHeight
        {
            get => _calculatedLineHeight.Value;
        }

        private decimal _lineHeightEm = 1.0M;

        [DataMember]
        public decimal LineHeightEm
        {
            get => Math.Round(_lineHeightEm, 2, MidpointRounding.ToEven);
            set => this.RaiseAndSetIfChanged(ref _lineHeightEm, Math.Round(value, 2, MidpointRounding.ToEven));
        }
    }

    [XmlRoot(Namespace = Constants.Namespace)]
    public class ImageElement : SlideElement
    {
        private string _filePath = "";
        public string FilePath
        {
            get => _filePath;
            set => this.RaiseAndSetIfChanged(ref _filePath, value);
        }
    }
}