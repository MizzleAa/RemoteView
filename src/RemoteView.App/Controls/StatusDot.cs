using System.Windows;
using System.Windows.Controls;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Controls;

/// <summary>
/// Session status dot (DESIGN-SYSTEM §4.1): 8px circle in the status color; errors also show a "!" shape so color is
/// not the only cue. Nothing is drawn when <see cref="State"/> is null (no session). Styled by <c>RV.StatusDot</c>.
/// </summary>
public sealed class StatusDot : Control
{
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State),
        typeof(SessionState?),
        typeof(StatusDot),
        new FrameworkPropertyMetadata(null));

    static StatusDot()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(StatusDot), new FrameworkPropertyMetadata(typeof(StatusDot)));
        FocusableProperty.OverrideMetadata(typeof(StatusDot), new FrameworkPropertyMetadata(false));
    }

    public SessionState? State
    {
        get => (SessionState?)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }
}
