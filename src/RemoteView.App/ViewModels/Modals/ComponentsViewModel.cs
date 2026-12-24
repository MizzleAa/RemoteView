using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Services;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>How a component row reads (icon and color together, DESIGN-SYSTEM §1-3).</summary>
public enum ComponentRowState
{
    /// <summary>Installed: a filled check in the connected color.</summary>
    Installed,

    /// <summary>Needed and not installed: a filled error icon in the error color.</summary>
    Missing,

    /// <summary>Optional and not installed: an empty circle in the secondary text color.</summary>
    Optional,
}

/// <summary>One row of the components modal: status, name, version, what it is for, and its official page when it is missing.</summary>
public sealed record ComponentRow(
    RemoteComponent Component,
    string Name,
    ComponentRowState State,
    string VersionText,
    string Purpose,
    string? LinkText,
    string? Note)
{
    public bool ShowsLink => LinkText is not null;

    public string AutomationId => "Modal.Components.Row." + Component;

    public string LinkAutomationId => "Modal.Components.Download." + Component;
}

/// <summary>
/// Needed components (GR-06, D9, S; order and weight since the user decision of 2026-12-21 "항상 앱 안", docs/plans/GR.md
/// §9): the WebView2 runtime first — the one every Google Remote connection needs —, then Microsoft Edge and Google Chrome
/// (optional: only the emergency "브라우저로 열기" uses them) and this PC's Chrome Remote Desktop host (optional), each with
/// its state and version; a missing one links its official https page (<see cref="ComponentLinks"/>), opened in the default
/// browser. The footer says whether Google Remote can open in the app. [다시 확인] (the secondary button, it keeps the
/// modal open) detects again in the background, for a user who just installed something. The app never downloads or
/// installs anything itself.
/// </summary>
public sealed partial class ComponentsViewModel : ModalViewModel
{
    private readonly IComponentProbe _probe;
    private readonly ISystemLauncher _launcher;
    private readonly IDialogService _dialogs;
    private readonly IClipboardText _clipboard;
    private readonly ILogger<ComponentsViewModel> _logger;

    [ObservableProperty]
    private IReadOnlyList<ComponentRow> _rows = [];

    /// <summary>
    /// The components this modal shows — Google Remote's — and so the only ones it detects. Tailscale (M8) has a row in
    /// the settings' '외부 접속' section instead (docs/plans/VPN.md D3), so this modal never reads its keys.
    /// </summary>
    internal static readonly IReadOnlyList<RemoteComponent> Shown =
    [
        RemoteComponent.WebView2Runtime, RemoteComponent.Edge, RemoteComponent.Chrome, RemoteComponent.ChromeRemoteDesktopHost,
    ];

    public ComponentsViewModel(
        IComponentProbe probe,
        ISystemLauncher launcher,
        IDialogService dialogs,
        IClipboardText clipboard,
        ILogger<ComponentsViewModel> logger)
        : base("Modal.Components", ModalSize.Small)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(logger);
        _probe = probe;
        _launcher = launcher;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _logger = logger;
        Title = Strings.Components_Title;
        PrimaryText = Strings.Common_Close;
        SecondaryText = Strings.Components_Recheck;

        // The registry and a few file versions (milliseconds): the modal opens with every row, so it is sized right at once.
        Show(Detect());
    }

    /// <summary>[다시 확인] keeps the modal open.</summary>
    public override ICommand? SecondaryCommand => RecheckCommand;

    /// <summary>
    /// The rows and the footer for <paramref name="check"/> (pure): the WebView2 runtime (needed) on top, the browsers and
    /// this PC's host below it (optional — a missing one is an empty circle, never an error).
    /// </summary>
    internal static (IReadOnlyList<ComponentRow> Rows, string Summary) Present(ComponentCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        IReadOnlyList<ComponentRow> rows =
        [
            Row(check.Statuses[RemoteComponent.WebView2Runtime], Strings.Components_WebView2, needed: true, Strings.Components_PurposeInApp, Strings.Components_Download, note: null),

            // Only the emergency "브라우저로 열기" opens a browser window.
            Row(check.Statuses[RemoteComponent.Edge], Strings.Browser_Edge, needed: false, Strings.Components_PurposeBrowser, Strings.Components_Download, note: null),
            Row(check.Statuses[RemoteComponent.Chrome], Strings.Browser_Chrome, needed: false, Strings.Components_PurposeBrowser, Strings.Components_Download, note: null),

            // Only to reach this PC from elsewhere: never needed to open a connection.
            Row(check.Statuses[RemoteComponent.ChromeRemoteDesktopHost], Strings.Components_CrdHost, needed: false, Strings.Components_PurposeHost, Strings.Components_SetupPage, Strings.Components_HostWinget),
        ];
        var summary = check.CanOpenInApp ? Strings.Components_SummaryInApp : Strings.Components_SummaryNoInApp;
        return (rows, summary);
    }

    private static ComponentRow Row(ComponentStatus status, string name, bool needed, string purpose, string linkText, string? note) =>
        new(
            status.Component,
            name,
            status.IsInstalled ? ComponentRowState.Installed : needed ? ComponentRowState.Missing : ComponentRowState.Optional,
            status.IsInstalled ? status.Version ?? Strings.Components_Installed : Strings.Components_Missing,
            purpose,
            status.IsInstalled ? null : linkText,
            status.IsInstalled ? null : note);

    /// <summary>
    /// The components of <see cref="Shown"/> and the browser the emergency browser window would open with (D16,
    /// automatic). Any thread (registry and files only).
    /// </summary>
    private ComponentCheck Detect() =>
        new(
            Shown.ToDictionary(component => component, _probe.Probe),
            BrowserSelection.Choose(_probe));

    private void Show(ComponentCheck check)
    {
        var (rows, summary) = Present(check);
        Rows = rows;
        FooterNote = summary;
    }

    /// <summary>
    /// [다시 확인]: detects again in the background and shows the result (the button is off meanwhile). The log line says
    /// whether Google Remote opens in the app now and what the emergency browser window would open with (QA-42; a UI test
    /// waits for its beginning).
    /// </summary>
    [RelayCommand]
    private async Task RecheckAsync()
    {
        var check = await Task.Run(Detect);
        Show(check);
        _logger.LogInformation(
            "Components checked again: in-app sessions can open: {CanOpenInApp}; a browser window would open with {Browser}",
            check.CanOpenInApp,
            check.Selection.IsFound ? check.Selection.Browser.ToString() : "no browser");
    }

    /// <summary>
    /// [다운로드 페이지] / [설정 페이지 열기]: the official page in the default browser; when that fails, an error that shows
    /// the address with [주소 복사].
    /// </summary>
    [RelayCommand]
    private async Task OpenDownloadAsync(ComponentRow? row)
    {
        if (row is null)
        {
            return;
        }

        var page = ComponentLinks.DownloadPage(row.Component);
        if (!_launcher.OpenUrl(page))
        {
            await _dialogs.ShowModalAsync(MessageViewModel.ErrorWithCopy(
                Strings.Components_OpenFailedTitle,
                Strings.Components_OpenFailedMessage,
                page.AbsoluteUri,
                _clipboard));
        }
    }
}

/// <summary>What the components modal detected: every component, and the browser the emergency browser window selects (D16).</summary>
internal sealed record ComponentCheck(
    IReadOnlyDictionary<RemoteComponent, ComponentStatus> Statuses,
    BrowserSelection Selection)
{
    /// <summary>The WebView2 runtime is installed: Google Remote opens in the app.</summary>
    public bool CanOpenInApp => Statuses[RemoteComponent.WebView2Runtime].IsInstalled;
}
