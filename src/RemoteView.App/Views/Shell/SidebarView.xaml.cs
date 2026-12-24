namespace RemoteView.App.Views.Shell;

public partial class SidebarView
{
    public SidebarView()
    {
        InitializeComponent();
    }

    /// <summary>Keyboard focus to the first sidebar button (after the focus left a session with Ctrl+Alt+← / →).</summary>
    public void FocusFirst() => FirstButton.Focus();
}
