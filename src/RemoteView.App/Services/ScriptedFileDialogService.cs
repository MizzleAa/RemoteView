#if DEBUG
using System.IO;
using Microsoft.Extensions.Logging;

namespace RemoteView.App.Services;

/// <summary>
/// UI tests only (<see cref="TestSwitches.FileDialogScript"/>, Debug builds): instead of showing a file dialog, reads
/// the answer the test wrote into the script file — one path per line — and deletes the file, so every dialog takes
/// exactly one answer. No file (or no line) is a cancelled dialog. The real dialogs are checked by hand (TESTING QA-29,
/// QA-30).
/// </summary>
internal sealed class ScriptedFileDialogService(string scriptPath, ILogger<ScriptedFileDialogService> logger) : IFileDialogService
{
    public string? PickFile(string title, IReadOnlyList<FileFilter> filters, string? initialDirectory = null) =>
        Answer(title).FirstOrDefault();

    public IReadOnlyList<string> PickFiles(string title, IReadOnlyList<FileFilter> filters) => Answer(title);

    public string? PickSaveFile(string title, string defaultFileName, IReadOnlyList<FileFilter> filters) =>
        Answer(title).FirstOrDefault();

    public string? PickFolder(string title) => Answer(title).FirstOrDefault();

    private List<string> Answer(string title)
    {
        List<string> paths;
        try
        {
            paths = [.. File.ReadAllLines(scriptPath).Select(line => line.Trim()).Where(line => line.Length > 0)];
            File.Delete(scriptPath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            paths = [];
        }

        logger.LogInformation("Test switch: file dialog '{Title}' answered from the script ({Count} paths)", title, paths.Count);
        return paths;
    }
}
#endif
