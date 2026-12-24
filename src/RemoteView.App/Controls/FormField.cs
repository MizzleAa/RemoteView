using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace RemoteView.App.Controls;

/// <summary>
/// Form row (DESIGN-SYSTEM §3.3): label on top (with "*" when required, and an optional <see cref="Accessory"/> such as a
/// link at the right end of the label line), the input, then its validation error (Caption, Danger) or a hint. Styled by
/// <c>RV.FormField</c>. The label also becomes the input's automation name. Tab goes to the input first, then to the
/// accessory, although the accessory sits above it.
/// </summary>
public sealed class FormField : ContentControl
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label),
        typeof(string),
        typeof(FormField),
        new FrameworkPropertyMetadata(string.Empty, OnLabelChanged));

    public static readonly DependencyProperty IsRequiredProperty = DependencyProperty.Register(
        nameof(IsRequired),
        typeof(bool),
        typeof(FormField),
        new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty HintProperty = DependencyProperty.Register(
        nameof(Hint),
        typeof(string),
        typeof(FormField),
        new FrameworkPropertyMetadata(null));

    public static readonly DependencyProperty AccessoryProperty = DependencyProperty.Register(
        nameof(Accessory),
        typeof(object),
        typeof(FormField),
        new FrameworkPropertyMetadata(null));

    static FormField()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(FormField), new FrameworkPropertyMetadata(typeof(FormField)));
        FocusableProperty.OverrideMetadata(typeof(FormField), new FrameworkPropertyMetadata(false));
        IsTabStopProperty.OverrideMetadata(typeof(FormField), new FrameworkPropertyMetadata(false));
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public bool IsRequired
    {
        get => (bool)GetValue(IsRequiredProperty);
        set => SetValue(IsRequiredProperty, value);
    }

    public string? Hint
    {
        get => (string?)GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    /// <summary>Shown at the right end of the label line (for example the "새 프로필" link next to "프로필").</summary>
    public object? Accessory
    {
        get => GetValue(AccessoryProperty);
        set => SetValue(AccessoryProperty, value);
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        NameContent();
    }

    private static void OnLabelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((FormField)d).NameContent();

    private void NameContent()
    {
        if (Content is DependencyObject input && string.IsNullOrEmpty(AutomationProperties.GetName(input)))
        {
            AutomationProperties.SetName(input, Label);
        }
    }
}
