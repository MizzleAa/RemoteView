using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using RemoteView.App.Services;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using AppThemeMode = RemoteView.Core.Model.ThemeMode;

namespace RemoteView.App.Theming;

/// <summary>
/// Applies the theme (SH-05) to WPF-UI (theme dictionary, window backdrops, system accent) and swaps the RemoteView
/// color tokens (Themes/Tokens.Light.xaml ↔ Tokens.Dark.xaml). "System" follows Windows live through WPF-UI's watcher.
/// The main window has no system backdrop, modals keep Mica (see <see cref="MainBackdrop"/>). UI thread only.
/// </summary>
public sealed class ThemeService : IThemeService
{
    /// <summary>
    /// The main window's backdrop: none (M0 V1, DESIGN-SYSTEM §6). With Mica, DWM treats the whole client area as glass
    /// and the GDI-drawn remote desktop (alpha 0) lets the backdrop show through; the window paints a solid background
    /// instead. WPF-UI applies the backdrop it is given to the main window and the windows it owns, so every theme change
    /// passes this one and then gives the open modals their own (Mica) back.
    /// </summary>
    private const WindowBackdropType MainBackdrop = WindowBackdropType.None;

    private const string LightTokens = "Themes/Tokens.Light.xaml";
    private const string DarkTokens = "Themes/Tokens.Dark.xaml";

    private readonly IAppSettingsService _settings;
    private readonly ILogger<ThemeService> _logger;
    private Window? _mainWindow;
    private bool _watching;

    public ThemeService(IAppSettingsService settings, ILogger<ThemeService> logger)
    {
        _settings = settings;
        _logger = logger;
        Mode = settings.Current.Theme;
        ApplicationThemeManager.Changed += OnApplicationThemeChanged;
    }

    public event EventHandler? Changed;

    public AppThemeMode Mode { get; private set; }

    public bool IsDark { get; private set; }

    /// <summary>Applies the saved mode to the main window (call before it is shown).</summary>
    public void Attach(Window mainWindow)
    {
        ArgumentNullException.ThrowIfNull(mainWindow);
        _mainWindow = mainWindow;
        Apply(Mode);
    }

    public void SetMode(AppThemeMode mode)
    {
        if (mode == Mode)
        {
            return;
        }

        Mode = mode;
        Apply(mode);
        _settings.SetTheme(mode);
        _logger.LogInformation("Theme set to {Mode}", mode);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Apply(AppThemeMode mode)
    {
        if (mode == AppThemeMode.System)
        {
            ApplicationThemeManager.ApplySystemTheme(updateAccent: true);
            if (_mainWindow is not null && !_watching)
            {
                SystemThemeWatcher.Watch(_mainWindow, MainBackdrop, updateAccents: true);
                _watching = true;
            }
        }
        else
        {
            if (_watching && _mainWindow is { IsLoaded: true })
            {
                SystemThemeWatcher.UnWatch(_mainWindow);
                _watching = false;
            }

            ApplicationThemeManager.Apply(mode == AppThemeMode.Dark ? ApplicationTheme.Dark : ApplicationTheme.Light, MainBackdrop, updateAccent: true);
        }

        // Use the real Windows accent variants (Dark1 in light, Light2 in dark) rather than computed ones.
        ApplicationAccentColorManager.ApplySystemAccent();
        SwapTokens(ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark);
        ApplyWindowBackdrops();
    }

    private void OnApplicationThemeChanged(ApplicationTheme theme, System.Windows.Media.Color accent)
    {
        // Also raised by the system watcher when Windows switches between light and dark: keep the real accent variants.
        ApplicationAccentColorManager.ApplySystemAccent();
        SwapTokens(theme == ApplicationTheme.Dark);

        // WPF-UI updates the window backdrops after raising this event (with Mica for a system switch): set ours after it.
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, ApplyWindowBackdrops);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The main window without a backdrop (<see cref="MainBackdrop"/>), the detached session windows likewise (LY-07: they
    /// hold sessions too, and WPF-UI leaves them alone because the main window does not own them); every open modal with
    /// its own (Mica), except in high contrast, where no window has one (review fix m4).
    /// </summary>
    /// <remarks>
    /// WPF-UI 4.3.0 (source at commit 153baad), checked for high contrast:
    /// <list type="bullet">
    /// <item><c>WindowBackdrop.ApplyBackdrop</c> does not check the theme: it sets the DWM backdrop it is given, Mica
    /// included, in high contrast too. Calling it for the modals would put Mica back.</item>
    /// <item><c>WindowBackgroundManager.UpdateBackground</c> uses None in the high contrast theme, for the window and the
    /// windows it owns. The owned windows only get the DWM attribute; their background stays transparent.</item>
    /// <item><c>FluentWindow.OnBackdropTypeChanged</c> (also run when the window is created) uses None in the high
    /// contrast theme and restores an opaque background (<c>WindowBackdrop.RemoveBackdrop</c>).</item>
    /// </list>
    /// So in high contrast the open modals get what a modal opened in high contrast has: no backdrop, opaque background.
    /// Back from high contrast they get a transparent background and Mica again, the steps FluentWindow takes.
    /// </remarks>
    private void ApplyWindowBackdrops()
    {
        if (_mainWindow is null)
        {
            return;
        }

        var theme = ApplicationThemeManager.GetAppTheme();
        WindowBackgroundManager.UpdateBackground(_mainWindow, theme, MainBackdrop);
        var others = Application.Current?.Windows.OfType<FluentWindow>().Where(window => !ReferenceEquals(window, _mainWindow)).ToList() ?? [];

        // Detached session windows: solid with the theme's window frame, like the main window. First, because WPF-UI gives
        // the windows they own (a modal opened over one) no backdrop as well; the modals get theirs back below.
        foreach (var window in others.Where(window => window.WindowBackdropType == WindowBackdropType.None))
        {
            WindowBackgroundManager.UpdateBackground(window, theme, WindowBackdropType.None);
        }

        var highContrast = IsHighContrast(theme);
        foreach (var window in others)
        {
            if (window.WindowBackdropType == WindowBackdropType.None)
            {
                continue;
            }

            if (highContrast)
            {
                _ = WindowBackdrop.RemoveBackdrop(window);
            }
            else if (WindowBackdrop.IsSupported(window.WindowBackdropType) && WindowBackdrop.RemoveBackground(window))
            {
                _ = WindowBackdrop.ApplyBackdrop(window, window.WindowBackdropType);
            }
        }
    }

    /// <summary>
    /// WPF-UI's high contrast theme (System mode follows Windows into it), or Windows high contrast while the app keeps
    /// its light or dark theme: system backdrops are off then.
    /// </summary>
    private static bool IsHighContrast(ApplicationTheme theme) =>
        theme == ApplicationTheme.HighContrast || SystemParameters.HighContrast;

    private void SwapTokens(bool dark)
    {
        var resources = Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        var dictionaries = resources.MergedDictionaries;
        var wanted = dark ? DarkTokens : LightTokens;
        for (var i = 0; i < dictionaries.Count; i++)
        {
            var source = dictionaries[i].Source?.OriginalString;
            if (source is null || !(source.EndsWith(LightTokens, StringComparison.OrdinalIgnoreCase) || source.EndsWith(DarkTokens, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (!source.EndsWith(wanted, StringComparison.OrdinalIgnoreCase))
            {
                dictionaries[i] = new ResourceDictionary { Source = new Uri("pack://application:,,,/RemoteView.App;component/" + wanted, UriKind.Absolute) };
            }

            break;
        }

        IsDark = dark;
    }
}
