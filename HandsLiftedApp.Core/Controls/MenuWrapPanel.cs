using System;
using Avalonia.Controls;
using Avalonia.Input;

namespace HandsLiftedApp.Core.Controls;

/// <summary>
/// A <see cref="WrapPanel"/> for the items of a submenu. Up and Down step through them in order: a horizontal WrapPanel
/// answers neither, so the menu's keyboard navigation would select nothing.
/// </summary>
public class MenuWrapPanel : WrapPanel, INavigableContainer
{
    IInputElement? INavigableContainer.GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        var count = Children.Count;
        if (count == 0) return null;

        var current = from is Control control ? Children.IndexOf(control) : -1;
        var index = direction switch
        {
            NavigationDirection.First => 0,
            NavigationDirection.Last => count - 1,
            NavigationDirection.Next or NavigationDirection.Down or NavigationDirection.Right => current + 1,
            _ => current < 0 ? count - 1 : current - 1,
        };

        if (wrap) index = (index + count) % count;
        return index >= 0 && index < count ? Children[index] : null;
    }
}
