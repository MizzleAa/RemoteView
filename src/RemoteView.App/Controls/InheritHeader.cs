using System.Windows;
using System.Windows.Controls;

namespace RemoteView.App.Controls;

/// <summary>
/// Header of an inheritable editor section (DESIGN-SYSTEM §3.3): section title, origin caption ("← 기본값") while
/// inherited, and the "상위 설정 사용" switch on the right. Its DataContext is the section view model
/// (<c>IsInherited</c>, <c>OriginCaption</c>). Styled by <c>RV.InheritHeader</c>.
/// </summary>
public sealed class InheritHeader : Control
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(InheritHeader),
        new FrameworkPropertyMetadata(string.Empty));

    public static readonly DependencyProperty SwitchAutomationIdProperty = DependencyProperty.Register(
        nameof(SwitchAutomationId),
        typeof(string),
        typeof(InheritHeader),
        new FrameworkPropertyMetadata(string.Empty));

    static InheritHeader()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(InheritHeader), new FrameworkPropertyMetadata(typeof(InheritHeader)));
        FocusableProperty.OverrideMetadata(typeof(InheritHeader), new FrameworkPropertyMetadata(false));
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Automation id of the switch, for example <c>Modal.ConnectionEditor.Display.Inherit</c>.</summary>
    public string SwitchAutomationId
    {
        get => (string)GetValue(SwitchAutomationIdProperty);
        set => SetValue(SwitchAutomationIdProperty, value);
    }
}
