using RemoteView.App.Resources;

namespace RemoteView.App.Services;

/// <summary>One file type of a file dialog: what the user reads and the pattern ("*.rdp", "*.xml;*.bak").</summary>
public sealed record FileFilter(string Description, string Pattern)
{
    /// <summary>mstsc remote desktop files (CM-10).</summary>
    public static FileFilter Rdp => new(Strings.FileFilter_Rdp, "*.rdp");

    /// <summary>mRemoteNG connection files (CM-09, confCons.xml).</summary>
    public static FileFilter MremoteNg => new(Strings.FileFilter_MremoteNg, "*.xml");

    public static FileFilter All => new(Strings.FileFilter_All, "*.*");
}

/// <summary>
/// The system file dialogs (docs/plans/M4.md §4.8), owned by the top modal (or the main window). View models use this
/// instead of dialog types; tests replace it with a fake, UI tests with a scripted answer (TestSwitches, Debug only).
/// Every method returns null (or an empty list) when the user cancels. UI thread only.
/// </summary>
public interface IFileDialogService
{
    /// <summary>One existing file. <paramref name="initialDirectory"/> is used when it exists.</summary>
    string? PickFile(string title, IReadOnlyList<FileFilter> filters, string? initialDirectory = null);

    /// <summary>One or more existing files.</summary>
    IReadOnlyList<string> PickFiles(string title, IReadOnlyList<FileFilter> filters);

    /// <summary>A file to write (the dialog asks before replacing an existing one).</summary>
    string? PickSaveFile(string title, string defaultFileName, IReadOnlyList<FileFilter> filters);

    /// <summary>An existing folder.</summary>
    string? PickFolder(string title);
}
