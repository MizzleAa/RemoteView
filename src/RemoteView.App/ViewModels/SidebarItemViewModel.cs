using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using RemoteView.App.Resources;

namespace RemoteView.App.ViewModels;

/// <summary>Sidebar buttons, top to bottom (DESIGN-SYSTEM §2.1).</summary>
public enum SidebarItemKind
{
    Connections,
    NewConnection,
    QuickConnect,
    Layout,
    SessionActions,
    FullScreen,
    Settings,
}

/// <summary>
/// A sidebar button: label and shortcut (tooltip "연결 목록 (Ctrl+K)"), command, and <see cref="IsActive"/> while the
/// modal it opened is showing (the 3px accent bar). The icon is chosen by the view.
/// </summary>
public sealed partial class SidebarItemViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isActive;

    public SidebarItemViewModel(SidebarItemKind kind, string label, string shortcut, ICommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        Kind = kind;
        Label = label;
        Shortcut = shortcut;
        Command = command;
        ToolTip = string.Format(CultureInfo.CurrentCulture, Strings.Sidebar_ToolTipFormat, label, shortcut);
        AutomationId = "Sidebar." + kind;
    }

    public SidebarItemKind Kind { get; }

    public string Label { get; }

    public string Shortcut { get; }

    public string ToolTip { get; }

    /// <summary><c>Sidebar.Connections</c>, <c>Sidebar.NewConnection</c>, …</summary>
    public string AutomationId { get; }

    public ICommand Command { get; }
}

/// <summary>
/// A recent connection on the empty state (SH-03): its name, and its host — or "Google 원격" for a Google Remote connection
/// (<see cref="IsGoogleRemote"/> also picks the row's icon, GR-01).
/// </summary>
public sealed record RecentConnectionViewModel(Guid Id, string Name, string Address, bool IsGoogleRemote = false);
