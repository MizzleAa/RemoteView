using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using RemoteView.App.Interop;
using RemoteView.App.Services;

namespace RemoteView.App.Views;

/// <summary>
/// <see cref="IClipboardText"/> over the WPF clipboard (UI thread). Reading (review fix A4) waits until the UI thread has
/// nothing more urgent (Background priority: the modal that asks is shown first), and never touches a clipboard that
/// belongs to this process: with RDP clipboard redirection, text copied in a remote session is owned by the session's
/// window here and rendered only when asked — reading it would wait on the UI thread for the server (seconds for a large
/// text or a slow link) and let window messages in meanwhile. The app's own copies are skipped too. A clipboard that
/// another app keeps open, or any other failure, reads as "no text" and fails a write; the log says only what kind of
/// failure it was (or that this process owns it), never the content.
/// </summary>
public sealed class ClipboardText : IClipboardText
{
    private readonly ILogger<ClipboardText> _logger;
    private readonly Dispatcher? _dispatcher;
    private readonly ISystemClipboard _clipboard;
    private readonly uint _processId;

    /// <param name="logger">Gets the kind of a failure only.</param>
    /// <param name="dispatcher">The UI thread's dispatcher (reads are queued there); null reads at once.</param>
    public ClipboardText(ILogger<ClipboardText> logger, Dispatcher? dispatcher)
        : this(logger, dispatcher, new WpfSystemClipboard(), (uint)Environment.ProcessId)
    {
    }

    /// <summary>Tests: <paramref name="clipboard"/> stands in for the system clipboard, <paramref name="processId"/> for this process.</summary>
    internal ClipboardText(ILogger<ClipboardText> logger, Dispatcher? dispatcher, ISystemClipboard clipboard, uint processId)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(clipboard);
        _logger = logger;
        _dispatcher = dispatcher;
        _clipboard = clipboard;
        _processId = processId;
    }

    /// <summary>
    /// The clipboard is not read when the window that owns it belongs to <paramref name="processId"/> (pure). No owner
    /// (0): nobody can be waited for, so it is read.
    /// </summary>
    internal static bool IsOwnedByThisProcess(uint ownerProcessId, uint processId) => ownerProcessId != 0 && ownerProcessId == processId;

    public async Task<string?> TryGetTextAsync()
    {
        if (_dispatcher is null)
        {
            return TryGetText();
        }

        try
        {
            // After input, layout and rendering: the modal that asks is on screen and answers before the clipboard is read.
            return await _dispatcher.InvokeAsync(TryGetText, DispatcherPriority.Background);
        }
        catch (OperationCanceledException)
        {
            // The dispatcher shut down first (the app is closing): nothing to offer.
            return null;
        }
    }

    public bool TrySetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            _clipboard.WriteText(text);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning("The clipboard could not be written ({Error})", ex.GetType().Name);
            return false;
        }
    }

    /// <summary>Reads now (on the dispatcher, or at once without one); never the clipboard of this process.</summary>
    internal string? TryGetText()
    {
        try
        {
            if (IsOwnedByThisProcess(_clipboard.OwnerProcessId(), _processId))
            {
                // A remote session's copy (rendered from the server only when asked) or the app's own: never waited for.
                _logger.LogDebug("The clipboard is owned by this process; not read");
                return null;
            }

            return _clipboard.ReadText();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Whatever the clipboard does, opening a modal must not fail: no offer then.
            _logger.LogDebug("The clipboard could not be read ({Error})", ex.GetType().Name);
            return null;
        }
    }
}

/// <summary>The clipboard as <see cref="ClipboardText"/> uses it (a seam for unit tests). UI thread only.</summary>
internal interface ISystemClipboard
{
    /// <summary>The process of the window that owns the clipboard, or 0 when no window owns it. Does not open the clipboard.</summary>
    uint OwnerProcessId();

    /// <summary>The clipboard's text, or null when it holds none. May throw (another app keeps the clipboard open).</summary>
    string? ReadText();

    /// <summary>Puts text on the clipboard. May throw.</summary>
    void WriteText(string text);
}

/// <summary>The real clipboard: WPF's <see cref="Clipboard"/> and the owner window's process (Win32).</summary>
internal sealed class WpfSystemClipboard : ISystemClipboard
{
    public uint OwnerProcessId() =>
        NativeMethods.GetClipboardOwner() is var owner && owner != IntPtr.Zero ? NativeMethods.WindowProcessId(owner) : 0;

    public string? ReadText() => Clipboard.ContainsText() ? Clipboard.GetText() : null;

    public void WriteText(string text) => Clipboard.SetText(text);
}
