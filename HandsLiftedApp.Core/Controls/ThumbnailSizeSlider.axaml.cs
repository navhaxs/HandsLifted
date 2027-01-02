using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using HandsLiftedApp.Core;
using HandsLiftedApp.Core.Views;

namespace HandsLiftedApp.Controls
{
    public partial class ThumbnailSizeSlider : UserControl
    {
        public static readonly StyledProperty<double> ValueProperty =
            AvaloniaProperty.Register<ThumbnailSizeSlider, double>(nameof(Value), defaultValue: 80d, defaultBindingMode: BindingMode.TwoWay);

        public double Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        /// <summary>
        /// Width of the panel the thumbnails are laid out in. When greater than 0 the slider snaps to
        /// column-count notches; at 0 (default) it behaves as the plain 50-150 slider.
        /// </summary>
        public static readonly StyledProperty<double> AvailableWidthProperty =
            AvaloniaProperty.Register<ThumbnailSizeSlider, double>(nameof(AvailableWidth), defaultValue: 0d);

        public double AvailableWidth
        {
            get => GetValue(AvailableWidthProperty);
            set => SetValue(AvailableWidthProperty, value);
        }

        private double[] _notches = Array.Empty<double>();

        // Set while the code moves the slider, so that only the user's moves write Value.
        private bool _syncing;

        static ThumbnailSizeSlider()
        {
            AvailableWidthProperty.Changed.AddClassHandler<ThumbnailSizeSlider>((s, _) => s.ApplyRange());
            ValueProperty.Changed.AddClassHandler<ThumbnailSizeSlider>((s, _) => s.SyncThumb());
        }

        public ThumbnailSizeSlider()
        {
            InitializeComponent();
            ApplyRange();
            Slider.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty || _syncing) return;
                Value = _notches.Length > 0 ? _notches[(int)Math.Round(Slider.Value)] : Slider.Value;
            };
        }

        private Slider Slider => this.FindControl<Slider>("ThumbnailSlider")!;

        private void ApplyRange()
        {
            var slider = Slider;
            _syncing = true;
            if (AvailableWidth <= 0)
            {
                _notches = Array.Empty<double>();
                slider.IsEnabled = true;
                slider.TickFrequency = 0.05;
                slider.SmallChange = 1;
                slider.LargeChange = 10;
                // Keep Minimum < Maximum at all times.
                slider.Maximum = 150;
                slider.Minimum = 50;
            }
            else
            {
                // The slider runs over notch numbers, not sizes: widths go as 1/columns, so a slider
                // in sizes would crowd the many-column notches into one end.
                var itemWidth = Globals.Instance.MainViewModel?.ItemWidth ?? 290;
                _notches = SlideGridMetrics.ColumnNotches(AvailableWidth - SlideGridMetrics.PanelInsetWidth, itemWidth);
                slider.TickFrequency = 1;
                slider.SmallChange = 1;
                slider.LargeChange = 1;
                slider.Minimum = 0;
                slider.Maximum = Math.Max(1, _notches.Length - 1); // Slider needs Minimum < Maximum.
                slider.IsEnabled = _notches.Length > 1;
            }

            _syncing = false;
            SyncThumb();
        }

        private void SyncThumb()
        {
            _syncing = true;
            Slider.Value = _notches.Length > 0 ? ShownNotch() : Value;
            _syncing = false;
        }

        // A size between two notches is laid out as the next one up (the panel stretches to fill).
        private int ShownNotch()
        {
            var index = Array.FindIndex(_notches, n => n >= Value - 0.001);
            return index < 0 ? _notches.Length - 1 : index;
        }

        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
        }

        private void ZoomInButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (_notches.Length > 0)
            {
                StepNotch(+1);
                return;
            }
            Value = Math.Min(150d, (double)((decimal)Value + 10m));
        }

        private void ZoomOutButton_OnClick(object? sender, RoutedEventArgs e)
        {
            if (_notches.Length > 0)
            {
                StepNotch(-1);
                return;
            }
            Value = Math.Max(50d, (double)((decimal)Value - 10m));
        }

        private void StepNotch(int direction) =>
            Value = _notches[Math.Clamp(ShownNotch() + direction, 0, _notches.Length - 1)];
    }
}
