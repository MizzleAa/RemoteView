using System.IO;
using Microsoft.Extensions.Logging;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;

namespace RemoteView.App.Services;

/// <summary>
/// App settings (theme, recent connections) kept in memory and written in the background after each change. UI thread
/// only. When the file cannot be read, defaults are used and the file is not overwritten. The Google Remote settings of
/// the file (<see cref="AppSettings.GoogleRemoteDefaultLaunch"/>, <see cref="AppSettings.GoogleRemoteBrowser"/>) are read
/// and written back as they are but no longer used: every Google Remote connection opens in the app (user decision
/// 2026-12-21, docs/plans/GR.md §9).
/// </summary>
public interface IAppSettingsService
{
    /// <summary>The current settings. Change them only through this service.</summary>
    AppSettings Current { get; }

    void Load();

    void SetTheme(ThemeMode theme);

    /// <summary>Moves a saved connection to the front of the recent list.</summary>
    void AddRecentConnection(Guid connectionId);

    /// <summary>Removes connections (for example deleted ones) from the recent list.</summary>
    void RemoveRecentConnections(IEnumerable<Guid> connectionIds);

    /// <summary>Raised after any change (theme, recent list).</summary>
    event EventHandler? Changed;

    /// <summary>Waits for pending writes (app exit).</summary>
    Task FlushAsync(TimeSpan timeout);
}

public sealed class AppSettingsService(IAppSettingsStore store, ILogger<AppSettingsService> logger) : IAppSettingsService
{
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private Task _lastWrite = Task.CompletedTask;
    private bool _readOnly;

    public event EventHandler? Changed;

    public AppSettings Current { get; private set; } = new();

    public void Load()
    {
        try
        {
            Current = store.Load();
            _readOnly = false;
        }
        catch (Exception ex) when (ex is DataStoreException or IOException or UnauthorizedAccessException)
        {
            // Theme and recent connections are cheap to lose, but a file we could not read is never overwritten.
            logger.LogWarning(ex, "Settings could not be loaded; using defaults without saving");
            Current = new AppSettings();
            _readOnly = true;
        }
    }

    public void SetTheme(ThemeMode theme)
    {
        if (Current.Theme == theme)
        {
            return;
        }

        Current.Theme = theme;
        OnChanged();
    }

    public void AddRecentConnection(Guid connectionId)
    {
        if (connectionId == Guid.Empty || (Current.RecentConnectionIds.Count > 0 && Current.RecentConnectionIds[0] == connectionId))
        {
            return;
        }

        Current.AddRecentConnection(connectionId);
        OnChanged();
    }

    public void RemoveRecentConnections(IEnumerable<Guid> connectionIds)
    {
        ArgumentNullException.ThrowIfNull(connectionIds);
        var removed = false;
        foreach (var id in connectionIds)
        {
            removed |= Current.RemoveRecentConnection(id);
        }

        if (removed)
        {
            OnChanged();
        }
    }

    public async Task FlushAsync(TimeSpan timeout)
    {
        try
        {
            await _lastWrite.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            logger.LogWarning("A settings write was still running at exit");
        }
    }

    private void OnChanged()
    {
        Changed?.Invoke(this, EventArgs.Empty);
        if (_readOnly)
        {
            return;
        }

        // Snapshot on the UI thread, write in the background, one write at a time (newest last). Clone copies every
        // setting: a hand-written copy would save defaults over values the file holds (the Google Remote ones are kept for
        // older builds although this one does not use them, GR.md §9).
        var snapshot = Current.Clone();
        _lastWrite = WriteAsync(snapshot);
    }

    private async Task WriteAsync(AppSettings snapshot)
    {
        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() => store.Save(snapshot)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Settings could not be saved");
        }
        finally
        {
            _writeGate.Release();
        }
    }
}
