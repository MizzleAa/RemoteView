using System.IO;
using System.Windows;
using Microsoft.Win32;
using RemoteView.App.Services;
using RemoteView.App.Views.Modals;

namespace RemoteView.App.Views;

/// <summary>
/// <see cref="IFileDialogService"/> with the Windows common dialogs (Microsoft.Win32). The dialog is owned by the top
/// modal that is open (the settings, the connection list, the import modal …), otherwise by the main window, so it opens
/// over what the user clicked and blocks only that. The dialogs are separate windows (no airspace issue).
/// </summary>
public sealed class FileDialogService : IFileDialogService
{
    public string? PickFile(string title, IReadOnlyList<FileFilter> filters, string? initialDirectory = null)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = FilterText(filters),
            CheckFileExists = true,
            Multiselect = false,
        };
        if (initialDirectory is not null && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return Show(dialog) ? dialog.FileName : null;
    }

    public IReadOnlyList<string> PickFiles(string title, IReadOnlyList<FileFilter> filters)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = FilterText(filters),
            CheckFileExists = true,
            Multiselect = true,
        };
        return Show(dialog) ? dialog.FileNames : [];
    }

    public string? PickSaveFile(string title, string defaultFileName, IReadOnlyList<FileFilter> filters)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = FilterText(filters),
            FileName = defaultFileName,
            AddExtension = true,
            OverwritePrompt = true,
        };
        return Show(dialog) ? dialog.FileName : null;
    }

    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title, Multiselect = false };
        return Show(dialog) ? dialog.FolderName : null;
    }

    /// <summary>"설명|*.rdp|모든 파일|*.*" (the format of Microsoft.Win32 dialogs).</summary>
    internal static string FilterText(IReadOnlyList<FileFilter> filters)
    {
        ArgumentNullException.ThrowIfNull(filters);
        return string.Join('|', filters.Select(filter => filter.Description + "|" + filter.Pattern));
    }

    private static bool Show(CommonDialog dialog) =>
        (Owner() is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true;

    /// <summary>The top modal that is open (windows are listed in the order they were created), else the main window.</summary>
    private static Window? Owner()
    {
        var application = Application.Current;
        if (application is null)
        {
            return null;
        }

        return application.Windows.OfType<ModalWindow>().LastOrDefault(window => window.IsVisible)
            ?? (application.MainWindow is { IsVisible: true } main ? main : null);
    }
}
