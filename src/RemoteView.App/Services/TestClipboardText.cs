#if DEBUG
using Microsoft.Extensions.Logging;

namespace RemoteView.App.Services;

/// <summary>
/// UI tests only (Debug builds, <see cref="TestSwitches.Clipboard"/>): a clipboard of the app's own that starts with the
/// test's text. The system clipboard of the person at the PC is never read or written. Writes stay in memory; the log
/// says only that one happened, never the text.
/// </summary>
internal sealed class TestClipboardText(string text, ILogger<TestClipboardText> logger) : IClipboardText
{
    private string? _text = text;

    public Task<string?> TryGetTextAsync() => Task.FromResult(_text);

    public bool TrySetText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _text = text;
        logger.LogInformation("Test clipboard: text written (the system clipboard is untouched)");
        return true;
    }
}
#endif
