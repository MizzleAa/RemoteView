using System.Windows;
using RemoteView.App.Resources;

namespace RemoteView.App.Views.Modals.Editor;

public partial class CredentialsSectionView
{
    /// <summary>
    /// Label of the "how" combo: "자격 증명" in the connection editor's basic section; the folder editor's credentials page
    /// (already titled "자격 증명") says "방식".
    /// </summary>
    public static readonly DependencyProperty ModeLabelProperty = DependencyProperty.Register(
        nameof(ModeLabel),
        typeof(string),
        typeof(CredentialsSectionView),
        new FrameworkPropertyMetadata(Strings.Editor_Credentials));

    public CredentialsSectionView()
    {
        InitializeComponent();
    }

    public string ModeLabel
    {
        get => (string)GetValue(ModeLabelProperty);
        set => SetValue(ModeLabelProperty, value);
    }
}
