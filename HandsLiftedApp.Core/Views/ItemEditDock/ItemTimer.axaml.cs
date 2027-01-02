using System;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Controls;
using HandsLiftedApp.Core.Models.UI;
using HandsLiftedApp.Data.Data.Models.Items;
using ReactiveUI.Reactive;

namespace HandsLiftedApp.Core.Views.ItemEditDock
{
    public partial class ItemTimer : UserControl
    {
        private IDisposable? _subscription;

        public ItemTimer()
        {
            InitializeComponent();

            DataContextChanged += (sender, args) =>
            {
                _subscription?.Dispose();
                
                if (DataContext is ItemAutoAdvanceTimer itemAutoAdvanceTimer)
                {
                    _subscription = itemAutoAdvanceTimer
                        .WhenAnyValue(x => x.IsEnabled)
                        .Skip(1) // skip initial value on subscribe - not an actual user toggle
                        .Subscribe(x =>
                        {
                            MessageBus.Current.SendMessage(new OnTimerEnabledToggleEvent());
                        });
                }
            };
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            _subscription?.Dispose();
            base.OnDetachedFromVisualTree(e);
        }

        public void OpenTimerFlyout()
        {
            EditButton.Flyout?.ShowAt(EditButton);
        }
    }
}