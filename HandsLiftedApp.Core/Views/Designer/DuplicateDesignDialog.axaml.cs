using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using HandsLiftedApp.Data.SlideTheme;

namespace HandsLiftedApp.Core.Views.Designer;

/// <summary>
/// Asks which type the duplicate of a theme is to be. Shown with <c>ShowDialog&lt;SlideThemeType?&gt;</c>:
/// null if cancelled. The source's type is preselected.
/// </summary>
public partial class DuplicateDesignDialog : Window
{
    /// <summary>For the XAML loader.</summary>
    public DuplicateDesignDialog() : this(new BaseSlideTheme())
    {
    }

    public DuplicateDesignDialog(BaseSlideTheme source)
    {
        InitializeComponent();
        HeadingText.Text = $"Duplicate \"{source.Name}\"";
        Choice(source.Type).IsChecked = true;
    }

    private RadioButton Choice(SlideThemeType type) => type switch
    {
        SlideThemeType.SongTheme => SongChoice,
        SlideThemeType.ScriptureTheme => ScriptureChoice,
        _ => GeneralChoice,
    };

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        ConfirmButton.Focus();
    }

    private void OnConfirm(object? sender, RoutedEventArgs e) => Close(
        SongChoice.IsChecked == true ? SlideThemeType.SongTheme
        : ScriptureChoice.IsChecked == true ? SlideThemeType.ScriptureTheme
        : SlideThemeType.General);

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);
}
