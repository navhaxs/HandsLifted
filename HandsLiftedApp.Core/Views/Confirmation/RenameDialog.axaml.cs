using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace HandsLiftedApp.Core.Views.Confirmation
{
    public partial class RenameDialog : Window
    {
        public string? ResultName { get; private set; }

        /// <summary>Returns why a name is not acceptable (shown in the dialog, which stays open), or null.</summary>
        public Func<string, string?>? Validate { get; init; }

        /// <param name="heading">Heading and window title; defaults to "Rename".</param>
        /// <param name="confirmText">Text of the confirm button; defaults to "Rename".</param>
        public RenameDialog(string currentName, string heading = "Rename", string confirmText = "Rename")
        {
            InitializeComponent();
            NameBox.Text = currentName;
            Title = heading;
            HeadingText.Text = heading;
            ConfirmButton.Content = confirmText;
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            NameBox.Focus();
            NameBox.SelectAll();
        }

        private void OnConfirmRename(object? sender, RoutedEventArgs e) => Confirm();

        private void NameBox_OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) Confirm();
        }

        private void Confirm()
        {
            var name = NameBox.Text?.Trim();
            if (string.IsNullOrEmpty(name)) return;

            var error = Validate?.Invoke(name);
            ErrorText.Text = error;
            ErrorText.IsVisible = error != null;
            if (error != null) return;

            ResultName = name;
            Close();
        }

        private void OnCancel(object? sender, RoutedEventArgs e) => Close();
    }
}
