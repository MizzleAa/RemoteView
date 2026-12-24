using System.Drawing;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;

namespace RemoteView.Rdp;

/// <summary>
/// The WinForms container of one session (the App puts it in <c>WindowsFormsHost.Child</c>). It lives for the whole
/// session; only the ActiveX inside it is replaced, and only for a new connection after a fatal error.
/// Handle creation and destruction are logged ("Rdp host handle created/destroyed", docs/plans/MVP.md §4.3) so UI
/// tests can prove that layout changes do not recreate it.
/// </summary>
/// <remarks>
/// A UserControl (a ContainerControl) so the ActiveX finds its container here. Do not change properties that make
/// WinForms recreate the handle (RightToLeft and the like): that would recreate the ActiveX and drop the connection.
/// The panel has no user-visible text of its own: the App gives it a localized accessible name through
/// <see cref="IRdpSessionView.HostControl"/> (<see cref="Control.AccessibleName"/> does not recreate the handle).
/// </remarks>
internal sealed class RdpHostPanel : UserControl
{
    private readonly Guid _sessionId;
    private readonly ILogger _logger;

    public RdpHostPanel(Guid sessionId, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _sessionId = sessionId;
        _logger = logger;
        Name = "RdpHostPanel";
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.Black;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _logger.LogInformation("Rdp host handle created (session {SessionId}, 0x{Handle:X})", _sessionId, Handle.ToInt64());
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _logger.LogInformation("Rdp host handle destroyed (session {SessionId}, 0x{Handle:X})", _sessionId, Handle.ToInt64());
        base.OnHandleDestroyed(e);
    }
}
