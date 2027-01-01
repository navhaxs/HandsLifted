using Avalonia.Controls;
using Avalonia.Interactivity;

namespace HandsLiftedApp.Core.Views.Confirmation
{
    public partial class MergeConfirmationWindow : Window
    {
        public bool Confirmed { get; private set; }

        public MergeConfirmationWindow(string message)
        {
            InitializeComponent();
            MessageText.Text = message;
        }

        private void OnConfirm(object? sender, RoutedEventArgs e)
        {
            Confirmed = true;
            Close();
        }

        private void OnCancel(object? sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
