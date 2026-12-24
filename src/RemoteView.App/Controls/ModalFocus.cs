using System.Windows;

namespace RemoteView.App.Controls;

/// <summary>
/// Marks the element that gets keyboard focus when a modal opens (for example the search box of the connection list).
/// The modal window looks for it after its content is loaded.
/// </summary>
public static class ModalFocus
{
    public static readonly DependencyProperty IsInitialProperty = DependencyProperty.RegisterAttached(
        "IsInitial",
        typeof(bool),
        typeof(ModalFocus),
        new FrameworkPropertyMetadata(false));

    public static bool GetIsInitial(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(IsInitialProperty);
    }

    public static void SetIsInitial(DependencyObject element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IsInitialProperty, value);
    }
}
