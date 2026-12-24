using System.IO;
using Microsoft.Extensions.Logging;
using RemoteView.App.Resources;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Import;
using RemoteView.Core.Services;

namespace RemoteView.App.Services;

/// <summary>Where an import goes (M4 D4): the top level, or a new top-level folder that wraps the plan.</summary>
public abstract record ImportDestination
{
    private ImportDestination()
    {
    }

    /// <summary>The plan's top-level nodes go to the end of the top level.</summary>
    public sealed record TopLevel : ImportDestination;

    /// <summary>A new folder <paramref name="Name"/> at the end of the top level holds the plan (it inherits everything).</summary>
    public sealed record NewFolder(string Name) : ImportDestination;
}

/// <summary>Why the connection file could not be loaded (shown once after startup).</summary>
/// <param name="Kind">Corrupt, from a newer version, or not accessible (locked, no permission).</param>
/// <param name="Message">The technical message (logs; never shown as the explanation).</param>
/// <param name="FilePath">The file, when known.</param>
public sealed record CatalogLoadFailure(DataStoreErrorKind Kind, string Message, string? FilePath)
{
    /// <summary>The explanation for the user, by kind (a locked file is not called corrupt).</summary>
    public string UserMessage => Kind switch
    {
        DataStoreErrorKind.UnsupportedSchemaVersion => Strings.Error_CatalogLoadNewerVersion,
        DataStoreErrorKind.Inaccessible => Strings.Error_CatalogLoadInaccessible,
        _ => Strings.Error_CatalogLoadCorrupt,
    };

    /// <summary>
    /// A backup can fix it: the file is damaged or from a newer version. A locked file (Inaccessible) may be fine — the
    /// fix is closing the other program, not replacing the content.
    /// </summary>
    public bool CanRestoreFromBackup => Kind != DataStoreErrorKind.Inaccessible;
}

/// <summary>
/// The app's connection catalog plus persistence policy. When loading fails the catalog stays empty and becomes
/// read-only, so the unreadable file is never overwritten. UI thread only (like <see cref="ConnectionCatalog"/>).
/// </summary>
public interface ICatalogService
{
    ConnectionCatalog Catalog { get; }

    /// <summary>True when the file could not be loaded: nothing is saved, mutating commands are disabled.</summary>
    bool IsReadOnly { get; }

    /// <summary>The load failure, or null.</summary>
    CatalogLoadFailure? LoadFailure { get; }

    /// <summary>
    /// Raised after <see cref="Load"/> when <see cref="IsReadOnly"/> changed (a restored backup ends the read-only
    /// session). The catalog's own Reset event comes earlier, while the old state still applies.
    /// </summary>
    event EventHandler? ReadOnlyChanged;

    /// <summary>Loads the catalog. Never throws for unreadable data: it switches to read-only instead.</summary>
    void Load();

    /// <summary>Saves the catalog. Returns false (after logging and showing an error) when read-only or the write failed.</summary>
    Task<bool> SaveAsync();

    /// <summary>Waits for a running save (app exit).</summary>
    Task FlushAsync(TimeSpan timeout);

    /// <summary>
    /// Replaces the connection file with <paramref name="backup"/> (M4 D11) and reloads: waits for a running save, restores
    /// in the background, then <see cref="Load"/> (a read-only session becomes writable). Returns false after showing why
    /// when the backup cannot be read or the file cannot be written; nothing changed then.
    /// </summary>
    Task<bool> RestoreBackupAsync(ConnectionBackup backup);

    /// <summary>
    /// Adds an import (CM-09, CM-10) on the UI thread — every node of the plan or none (<c>AddImported</c>) — and saves.
    /// Returns null after showing why when the session is read-only, the plan is invalid, adding or saving failed (any
    /// exception, also from a <c>Changed</c> handler); the imported nodes are removed again then, so the list and the
    /// file never differ. An empty plan changes nothing.
    /// </summary>
    Task<ImportCommit?> ImportAsync(ImportPlan plan, ImportDestination destination);
}

public sealed class CatalogService(
    ConnectionCatalog catalog,
    IConnectionBackupStore backups,
    IDialogService dialogs,
    ILogger<CatalogService> logger) : ICatalogService
{
    private Task _lastSave = Task.CompletedTask;

    public event EventHandler? ReadOnlyChanged;

    public ConnectionCatalog Catalog { get; } = catalog;

    public bool IsReadOnly => LoadFailure is not null;

    public CatalogLoadFailure? LoadFailure { get; private set; }

    public void Load()
    {
        var wasReadOnly = IsReadOnly;
        try
        {
            var result = Catalog.Load();
            LoadFailure = null;
            logger.LogInformation("Connections loaded: {Count} nodes", Catalog.Count);
            if (result.DroppedDeviceLinkCount > 0)
            {
                // How many and which connections — never the dropped text (unchecked, it may hold anything; GR-08).
                logger.LogWarning(
                    "{Count} stored Google Remote device links were not device links and were dropped; those connections open the device list and the next save removes the text (connections {ConnectionIds})",
                    result.DroppedDeviceLinkCount,
                    string.Join(", ", result.DroppedDeviceLinkIds));
            }
        }
        catch (DataStoreException ex)
        {
            // The file is left untouched by the store; never write over it (read-only).
            logger.LogError(ex, "Connection file could not be loaded ({Kind}); opening read-only", ex.Kind);
            LoadFailure = new CatalogLoadFailure(ex.Kind, ex.Message, ex.FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A store that does not wrap file access errors: locked or no permission, not corrupt.
            logger.LogError(ex, "Connection file could not be opened; opening read-only");
            LoadFailure = new CatalogLoadFailure(DataStoreErrorKind.Inaccessible, ex.Message, null);
        }

        if (wasReadOnly != IsReadOnly)
        {
            ReadOnlyChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task<bool> SaveAsync()
    {
        if (IsReadOnly)
        {
            logger.LogWarning("Save skipped: the connection file is read-only for this session");
            await dialogs.ShowErrorAsync(Strings.Error_CatalogSaveTitle, Strings.Error_CatalogReadOnly);
            return false;
        }

        var save = Catalog.SaveAsync();
        _lastSave = save;
        try
        {
            await save;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DataStoreException)
        {
            logger.LogError(ex, "Connections could not be saved");
            await dialogs.ShowErrorAsync(Strings.Error_CatalogSaveTitle, Strings.Error_CatalogSaveMessage, ex.Message);
            return false;
        }
    }

    public async Task FlushAsync(TimeSpan timeout)
    {
        try
        {
            await _lastSave.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            logger.LogWarning("A connection save was still running at exit");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DataStoreException)
        {
            // Already logged and reported by SaveAsync.
        }
    }

    public async Task<bool> RestoreBackupAsync(ConnectionBackup backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        var name = Path.GetFileName(backup.FilePath);

        // A save still running would write the old content over the restored file.
        try
        {
            await _lastSave;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DataStoreException)
        {
            // Already logged and reported by SaveAsync.
        }

        try
        {
            await Task.Run(() => backups.Restore(backup));
        }
        catch (DataStoreException ex)
        {
            logger.LogError(ex, "Backup {Backup} could not be restored ({Kind}); nothing changed", name, ex.Kind);
            await dialogs.ShowErrorAsync(Strings.Error_RestoreTitle, Strings.Error_RestoreUnreadable, name);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "Backup {Backup} could not be restored: the connection file could not be written; nothing changed", name);
            await dialogs.ShowErrorAsync(Strings.Error_RestoreTitle, Strings.Error_RestoreWrite, ex.Message);
            return false;
        }

        logger.LogInformation("Connections restored from backup {Backup}", name);
        Load();
        if (IsReadOnly)
        {
            await dialogs.ShowErrorAsync(Strings.Error_RestoreTitle, Strings.Error_RestoreReload, LoadFailure?.Message);
            return false;
        }

        return true;
    }

    public async Task<ImportCommit?> ImportAsync(ImportPlan plan, ImportDestination destination)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(destination);
        if (IsReadOnly)
        {
            logger.LogWarning("Import skipped: the connection file is read-only for this session");
            await dialogs.ShowErrorAsync(Strings.Error_ImportTitle, Strings.Error_CatalogReadOnly);
            return null;
        }

        var placed = destination is ImportDestination.NewFolder folder ? plan.WithRootFolder(folder.Name) : plan;

        // The plan's top-level nodes that are not in the list yet: what a failed commit may have to take out again (an
        // id that exists already makes AddImported refuse the plan, and that node is never touched).
        var roots = placed.Nodes.Where(node => node.ParentId is null && Catalog.Find(node.Id) is null).Select(node => node.Id).ToList();
        ImportCommit commit;
        try
        {
            commit = Catalog.AddImported(placed, parentId: null);
        }
        catch (Exception ex)
        {
            // AddImported checks every node before it adds one: an invalid plan changed nothing. Anything thrown after the
            // nodes went in (a Changed handler) is undone here, so the list never shows what the file does not have.
            if (RemoveImported(roots) == 0 && ex is ArgumentException)
            {
                logger.LogError(ex, "Import of {Source} rejected: the plan is invalid; nothing changed", plan.Source);
                await dialogs.ShowErrorAsync(Strings.Error_ImportTitle, Strings.Error_ImportInvalid);
            }
            else
            {
                logger.LogError(ex, "Import of {Source} failed while its nodes were added; they were removed again", plan.Source);
                await dialogs.ShowErrorAsync(Strings.Error_ImportTitle, Strings.Error_ImportUnexpected, ex.Message);
            }

            return null;
        }

        if (commit.RootIds.Count == 0)
        {
            return commit;
        }

        try
        {
            var save = Catalog.SaveAsync();
            _lastSave = save;
            await save;
        }
        catch (Exception ex)
        {
            // All or nothing: the file still has the old content, so the list goes back to it — whatever the save threw.
            logger.LogError(ex, "Import of {Source} could not be saved; the imported nodes were removed again", plan.Source);
            RemoveImported(commit.RootIds);
            var known = ex is IOException or UnauthorizedAccessException or DataStoreException;
            await dialogs.ShowErrorAsync(Strings.Error_ImportTitle, known ? Strings.Error_ImportSave : Strings.Error_ImportUnexpected, ex.Message);
            return null;
        }

        logger.LogInformation(
            "Import of {Source} saved: {Connections} connections, {Folders} folders, {Secrets} passwords, {Skipped} skipped, {Warnings} warnings",
            plan.Source,
            commit.Connections,
            commit.Folders,
            plan.SecretsImported,
            plan.Skipped,
            plan.Warnings);
        return commit;
    }

    /// <summary>
    /// Takes imported top-level nodes (with everything below them) out of the list again and returns how many were still
    /// there. A Changed handler that throws does not stop the rest: Delete removes the nodes before it raises the event.
    /// </summary>
    private int RemoveImported(IReadOnlyList<Guid> rootIds)
    {
        var removed = 0;
        foreach (var id in rootIds)
        {
            if (Catalog.Find(id) is null)
            {
                continue;
            }

            removed++;
            try
            {
                Catalog.Delete(id);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "A Changed handler failed while imported node {NodeId} was removed again", id);
            }
        }

        return removed;
    }
}
