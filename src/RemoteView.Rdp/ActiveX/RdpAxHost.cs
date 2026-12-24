using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using MSTSCLib;

namespace RemoteView.Rdp.ActiveX;

/// <summary>
/// AxHost for one RDP ActiveX instance (no AxImp wrapper, RDP-HOSTING-GUIDE §1.1). The ActiveX is created when the
/// handle is created; <see cref="RdpAxControl.Create"/> drives that and falls back to the next CLSID on failure.
/// </summary>
internal sealed class RdpAxHost : AxHost
{
    private readonly RdpEventSink _sink;
    private readonly ILogger _logger;
    private ConnectionPointCookie? _cookie;

    public RdpAxHost(RdpClientClass clientClass, RdpEventSink sink, ILogger logger)
        : base(clientClass.Clsid)
    {
        ClientClass = clientClass;
        _sink = sink;
        _logger = logger;
    }

    public RdpClientClass ClientClass { get; }

    /// <summary>The control's main interface, or null until the ActiveX instance exists.</summary>
    public IMsRdpClient9? Client { get; private set; }

    /// <summary>True while the IMsTscAxEvents sink is connected.</summary>
    public bool IsSinkConnected => _cookie is not null;

    /// <summary>Disconnects the event sink. Called before the host is removed and disposed (RDP-HOSTING-GUIDE §2-6).</summary>
    public void DisconnectSink()
    {
        var cookie = _cookie;
        _cookie = null;
        if (cookie is null)
        {
            return;
        }

        try
        {
            cookie.Disconnect();
        }
        catch (Exception ex) when (ComErrors.IsComFailure(ex))
        {
            _logger.LogWarning("RDP event sink disconnect failed: HRESULT 0x{HResult:X8}", ex.HResult);
        }
    }

    /// <summary>`as` on a COM object is a QueryInterface: null means the class does not implement IMsRdpClient9.</summary>
    protected override void AttachInterfaces() => Client = GetOcx() as IMsRdpClient9;

    protected override void CreateSink()
    {
        var ocx = GetOcx();
        if (ocx is null)
        {
            return;
        }

        try
        {
            _cookie = new ConnectionPointCookie(ocx, _sink, typeof(IMsTscAxEvents));
        }
        catch (Exception ex) when (ComErrors.IsComFailure(ex))
        {
            _logger.LogError("RDP event sink connect failed for {ClassName}: HRESULT 0x{HResult:X8}", ClientClass.Name, ex.HResult);
        }
    }

    protected override void DetachSink() => DisconnectSink();
}
