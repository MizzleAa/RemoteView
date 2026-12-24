using AppThemeMode = RemoteView.Core.Model.ThemeMode;

namespace RemoteView.App.Services;

/// <summary>App theme (SH-05): follow the system, light or dark. Changes apply immediately and are saved.</summary>
public interface IThemeService
{
    /// <summary>The selected mode.</summary>
    AppThemeMode Mode { get; }

    /// <summary>True when the effective theme is dark (also when <see cref="Mode"/> is System and Windows is dark).</summary>
    bool IsDark { get; }

    /// <summary>Applies <paramref name="mode"/> now and saves it in the app settings.</summary>
    void SetMode(AppThemeMode mode);

    /// <summary>Raised after the effective theme or the mode changed.</summary>
    event EventHandler? Changed;
}
