using Avalonia.Controls;
using Avalonia.Threading;
using HandsLiftedApp.Data.SlideTheme;

namespace HandsLiftedApp.Views.Editor
{
    public partial class SlideDesignerWindow : Window
    {
        public SlideDesignerWindow()
        {
            InitializeComponent();
            // The editor fits the slide once, at its first size, which here is from before the window is maximized.
            // Posted: the fit needs the layout at the new size.
            SizeChanged += (_, _) => Dispatcher.UIThread.Post(Designer.FitLayout, DispatcherPriority.Background);
        }

        /// <summary>Selects <paramref name="theme"/> in the theme list.</summary>
        public void ShowTheme(BaseSlideTheme theme) => Designer.SelectDesign(theme);
    }
}
