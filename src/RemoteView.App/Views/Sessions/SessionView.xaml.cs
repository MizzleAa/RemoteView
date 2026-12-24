using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using System.Windows.Threading;
using RemoteView.App.Converters;
using RemoteView.App.GoogleRemote;
using RemoteView.App.Sessions;
using RemoteView.Rdp;

namespace RemoteView.App.Views.Sessions;

/// <summary>
/// The view of one session. Its host depends on the kind of session and is made once: an RDP session's host control
/// (<see cref="IRdpSessionView.HostControl"/>) goes into a WindowsFormsHost — made only for RDP — and stays there until
/// <see cref="Detach"/>; an in-app Google Remote session (B) hands its one WebView2 control
/// (<see cref="IWebSessionView.HostElement"/>, the web host); a Google Remote browser window (A) has no host (its remote
/// desktop is outside the app), only the status screen as its placeholder. Either host is hidden — never covered — while
/// the status screen shows. Tab switches and layout changes only change visibility or move this view (the HWND is
/// reparented, never recreated). It reports the pane size in physical pixels, names the host for screen readers ("원격 화면:
/// web-01"), and starts the connection once it is laid out (RDP-HOSTING-GUIDE §8).
/// </summary>
public partial class SessionView
{
    private readonly SessionViewModel _viewModel;

    /// <summary>The RDP host (null for Google Remote) and the session's control inside it.</summary>
    private readonly WindowsFormsHost? _host;
    private readonly System.Windows.Forms.Control? _hostControl;

    /// <summary>The in-app Google Remote session's web control (null otherwise).</summary>
    private readonly IWebSessionView? _web;

    private bool _startScheduled;
    private bool _detached;

    public SessionView(SessionViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        if (viewModel.Rdp is { } rdp)
        {
            (_host, _hostControl) = CreateRdpHost((IRdpSessionView)rdp);
        }
        else if (viewModel.Session is IWebSessionView web)
        {
            _web = web;
            CreateWebHost(web.HostElement);
        }

        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        SizeChanged += (_, _) => PushDisplay();
        IsVisibleChanged += (_, _) => PushDisplay();
        Loaded += OnLoaded;
    }

    public SessionViewModel ViewModel => _viewModel;

    /// <summary>
    /// The remote desktop has the keyboard focus: the session's RDP window or one of its children, or the in-app web page.
    /// Never for a browser window session: its remote desktop is not in the app.
    /// </summary>
    public bool RemoteHasFocus => !_detached && (_hostControl is { ContainsFocus: true } || _web is { HasFocus: true });

    /// <summary>
    /// <paramref name="element"/> is this session's web host or the browser inside it (in-app Google Remote): its GotFocus
    /// is a click into the page, which makes the pane active (no WM_PARENTNOTIFY from the browser's own window, GR.md §5.7).
    /// </summary>
    public bool IsWebHost(object? element) =>
        !_detached && _web is { HostElement: { } host }
        && (ReferenceEquals(element, host) || (element is Visual visual && visual.IsDescendantOf(host)));

    /// <summary>
    /// Focus after a tab switch, a closed modal or a session that took the tab's place (review fix n8 of 2026-12-21): the
    /// remote desktop when it is shown, otherwise the status screen's first button, which is its main one (so the keyboard
    /// keeps working on the error screen and the placeholder — for a browser window that is [앱 안에서 다시 열기], for a
    /// Tailscale hint [Tailscale 열기|받기]). The buttons are tried in the order of the status screen's button row (a source
    /// test keeps the two the same); [편집] never comes first, and [닫기] never gets it: a stray Enter must not close the tab
    /// (and its browser window). While connecting, a Tailscale button comes before [취소]: Enter never ends the attempt.
    /// </summary>
    public void FocusContent()
    {
        if (_detached || !IsVisible)
        {
            return;
        }

        if (_viewModel.ShowsRemote)
        {
            _viewModel.Focus();
            return;
        }

        foreach (var button in new Control[] { ReopenInAppButton, BringToFrontButton, ComponentsButton, OpenTailscaleButton, DownloadTailscaleButton, ReconnectButton, RemoteAccessGuideButton, CancelButton })
        {
            if (button.IsVisible && button.IsEnabled)
            {
                button.Focus();
                return;
            }
        }
    }

    /// <summary>
    /// Lets go of the host control (WindowsFormsHost.Child = null) and disposes the WindowsFormsHost. The session is
    /// disposed right after and disposes the host control itself.
    /// </summary>
    public void Detach()
    {
        if (_detached)
        {
            return;
        }

        _detached = true;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        if (Parent is Panel panel)
        {
            panel.Children.Remove(this);
        }

        if (_host is not null)
        {
            _host.Child = null;
            _host.Dispose();
        }

        if (_web is not null)
        {
            // The session disposes its control (it did already when it closed); the view only lets go of it.
            BindingOperations.ClearBinding(_web.HostElement, VisibilityProperty);
            Root.Children.Remove(_web.HostElement);
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        PushDisplay();
    }

    /// <summary>
    /// The WindowsFormsHost of an RDP session, below the status screen and hidden (not collapsed: it keeps the pane's
    /// size) while the status screen shows. The host control is named after the tab for screen readers (MVP §4.3);
    /// setting the name does not recreate its handle.
    /// </summary>
    private (WindowsFormsHost Host, System.Windows.Forms.Control Control) CreateRdpHost(IRdpSessionView rdp)
    {
        var control = rdp.HostControl;
        var host = new WindowsFormsHost { Child = control };
        AutomationProperties.SetAutomationId(host, "Session.Host");
        host.SetBinding(VisibilityProperty, new Binding(nameof(SessionViewModel.ShowsRemote))
        {
            Converter = new BoolToVisibilityConverter(),
            ConverterParameter = "Hidden",
        });
        Root.Children.Insert(0, host);
        control.AccessibleName = _viewModel.HostAccessibleName;
        if (TestSwitches.HostProbe)
        {
            // UI test probe (M0 V1): the idle host panel in place of the connecting screen; the session never connects.
            BindingOperations.ClearBinding(host, VisibilityProperty);
            host.Visibility = Visibility.Visible;
            StatusScreen.Visibility = Visibility.Collapsed;
        }

        return (host, control);
    }

    /// <summary>
    /// The web host of an in-app Google Remote session (B): below the status screen like the RDP host and hidden (not
    /// collapsed) while the status screen shows, named for screen readers like the RDP window. Its default background is
    /// the theme's surface (set by the control itself), so a page that has not painted yet never flashes white.
    /// </summary>
    private void CreateWebHost(FrameworkElement element)
    {
        AutomationProperties.SetAutomationId(element, "Session.WebHost");
        AutomationProperties.SetName(element, _viewModel.HostAccessibleName);
        element.SetBinding(VisibilityProperty, new Binding(nameof(SessionViewModel.ShowsRemote))
        {
            Converter = new BoolToVisibilityConverter(),
            ConverterParameter = "Hidden",
        });
        Root.Children.Insert(0, element);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_startScheduled)
        {
            return;
        }

        // Connect once the "connecting" screen is drawn and the pane has its final size (the first Connect in a
        // process blocks the UI thread for about a second).
        _startScheduled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (_detached)
            {
                return;
            }

            PushDisplay();
            if (!TestSwitches.HostProbe)
            {
                _viewModel.Start();
            }
        });
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_detached)
        {
            return;
        }

        if (e.PropertyName == nameof(SessionViewModel.ShowsRemote) && !_viewModel.ShowsRemote && _web is { HasFocus: true })
        {
            // Review fix m1: the in-app page had the keyboard and a status screen replaces it (an error, the end). The hidden
            // page would keep the keys: the status screen's main button takes them once it is laid out. A browser that
            // ended still counts as focused here: the session raises the error first and lets go of the focus after.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, FocusContent);
            return;
        }

        if (e.PropertyName != nameof(SessionViewModel.HostAccessibleName))
        {
            return;
        }

        if (_hostControl is not null)
        {
            _hostControl.AccessibleName = _viewModel.HostAccessibleName;
        }

        if (_web is not null)
        {
            AutomationProperties.SetName(_web.HostElement, _viewModel.HostAccessibleName);
        }
    }

    /// <summary>The pane size in physical pixels. A hidden tab uses its pane's size (all tabs of a pane share it).</summary>
    private void PushDisplay()
    {
        if (_detached || !IsLoaded)
        {
            return;
        }

        FrameworkElement area = ActualWidth > 0 && ActualHeight > 0 ? this : Parent as FrameworkElement ?? this;
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = (int)Math.Round(area.ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Round(area.ActualHeight * dpi.DpiScaleY);
        _viewModel.UpdateDisplay(width, height, (int)Math.Round(dpi.DpiScaleX * 100));
    }
}
