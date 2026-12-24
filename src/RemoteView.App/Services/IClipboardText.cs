namespace RemoteView.App.Services;

/// <summary>
/// The system clipboard as text (GR-04, GR-06). The connection editor and quick connect read it once when they open and
/// offer a Google Remote device link the user copied — only when <c>GoogleRemoteLink.TryNormalizeDeviceUrl</c> accepts
/// it; an error that shows an address can copy it. View models see this interface only (no WPF type). UI thread only.
/// Never throws, and nothing that goes through it is logged (GR-08: the clipboard may hold anything).
/// </summary>
public interface IClipboardText
{
    /// <summary>
    /// The clipboard's text, read later — once the UI thread has shown what is opening (Background priority, review fix
    /// A4): reading can wait for the clipboard's owner (a slow remote session, another app that keeps it open), and a
    /// modal must be up and usable first. The task completes on the UI thread. Null when the clipboard holds no text,
    /// cannot be read, or belongs to this process — a remote session's copy (RDP clipboard redirection renders it only
    /// when asked, from the server) or the app's own: it is never read then.
    /// </summary>
    Task<string?> TryGetTextAsync();

    /// <summary>Puts <paramref name="text"/> on the clipboard. False when it could not be written.</summary>
    bool TrySetText(string text);
}
