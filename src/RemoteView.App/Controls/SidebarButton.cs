using System.Windows;
using System.Windows.Controls;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;

namespace RemoteView.App.Controls;

/// <summary>
/// Icon-only sidebar button (DESIGN-SYSTEM §2.1): 36×36, 20px Fluent icon, hover/pressed fills, 3px accent bar while
/// <see cref="IsActive"/> (its modal is open). Styled by <c>RV.SidebarButton</c> in Themes/Styles.xaml.
/// </summary>
public sealed class SidebarButton : Button
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon),
        typeof(SymbolRegular),
        typeof(SidebarButton),
        new FrameworkPropertyMetadata(SymbolRegular.Empty));

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive),
        typeof(bool),
        typeof(SidebarButton),
        new FrameworkPropertyMetadata(false));

    static SidebarButton()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SidebarButton), new FrameworkPropertyMetadata(typeof(SidebarButton)));
    }

    public SymbolRegular Icon
    {
        get => (SymbolRegular)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }
}
