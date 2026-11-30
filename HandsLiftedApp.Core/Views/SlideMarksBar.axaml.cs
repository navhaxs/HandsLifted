using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using HandsLiftedApp.Core.Models.UI;

namespace HandsLiftedApp.Core.Views
{
    /// <summary>The floating "N slides selected  [Clear]" bar for marked slides (see SlideMarks).</summary>
    public partial class SlideMarksBar : UserControl
    {
        public SlideMarksBar()
        {
            AvaloniaXamlLoader.Load(this);
        }

        // Only unmarks: never navigates, never touches the active slide or the projector, and is not an undo step.
        private void OnClearClick(object? sender, RoutedEventArgs e)
        {
            SlideMarks.Instance.Clear();
            e.Handled = true;
        }
    }
}
