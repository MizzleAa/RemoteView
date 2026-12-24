using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using MSTSCLib;
using RemoteView.Core.Sessions;
using RemoteView.Rdp.Settings;

namespace RemoteView.Rdp.ActiveX;

/// <summary>
/// <see cref="IRdpControl"/> over one <see cref="RdpAxHost"/>: the only place (with <see cref="RdpSettingsApplier"/>)
/// that calls MSTSCLib. Owned and called by <see cref="RdpSession"/> on the UI thread, which guards and logs every call.
/// </summary>
internal sealed class RdpAxControl : IRdpControl
{
    private readonly Control _parent;
    private readonly RdpAxHost _host;
    private readonly IMsRdpClient9 _client;
    private readonly ILogger _logger;
    private bool _disposed;

    private RdpAxControl(Control parent, RdpAxHost host, IMsRdpClient9 client, ILogger logger)
    {
        _parent = parent;
        _host = host;
        _client = client;
        _logger = logger;
    }

    public string ClassName => _host.ClientClass.Name;

    /// <summary>
    /// Creates the ActiveX inside <paramref name="parent"/>, trying <paramref name="classes"/> in order
    /// (RDP-HOSTING-GUIDE §1.2). A class fails at handle creation (CoCreateInstance runs then), so each attempt
    /// creates the handle inside the try block and the next class is tried on failure. Returns null when none works.
    /// </summary>
    public static RdpAxControl? Create(Control parent, IRdpControlEvents events, IReadOnlyList<RdpClientClass> classes, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(classes);
        ArgumentNullException.ThrowIfNull(logger);

        // In-place activation needs the container window. A panel that has never been shown (or has no parent yet,
        // which parks it in WinForms' parking window) gets one here; connecting works that way (M0 V7, 2026-12-18).
        _ = parent.Handle;

        foreach (var clientClass in classes)
        {
            var host = new RdpAxHost(clientClass, new RdpEventSink(events, logger), logger) { Dock = DockStyle.Fill };
            try
            {
                parent.Controls.Add(host);

                // CreateControl() does nothing while the control is not visible (hidden or never-shown panel).
                // Reading Handle forces creation; the control then connects normally (M0 V7, 2026-12-18).
                host.CreateControl();
                if (!host.IsHandleCreated)
                {
                    _ = host.Handle;
                }

                if (host.Client is { } client && host.IsSinkConnected)
                {
                    logger.LogInformation("RDP ActiveX created from {ClassName} {Clsid}", clientClass.Name, clientClass.Clsid);
                    return new RdpAxControl(parent, host, client, logger);
                }

                logger.LogWarning(
                    "RDP ActiveX class {ClassName} created without {Missing}",
                    clientClass.Name,
                    host.Client is null ? "IMsRdpClient9" : "event sink");
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or ThreadStateException))
            {
                // For example CLASS_E_CLASSNOTAVAILABLE (MsRdpClient12 on Windows 11 24H2) or REGDB_E_CLASSNOTREG.
                logger.LogWarning(
                    "RDP ActiveX class {ClassName} unavailable: {ExceptionType} HRESULT 0x{HResult:X8}",
                    clientClass.Name,
                    ex.GetType().Name,
                    ex.HResult);
            }

            Release(parent, host);
        }

        logger.LogError("No RDP ActiveX class could be created ({Count} tried)", classes.Count);
        return null;
    }

    public bool Apply(RdpConnectPlan plan) => RdpSettingsApplier.Apply(_client, _host.GetOcx(), plan, _logger);

    public void Connect() => _client.Connect();

    public void Disconnect() => _client.Disconnect();

    public RdpCloseStatus RequestClose() =>
        _client.RequestClose() == ControlCloseStatus.controlCloseWaitForEvents ? RdpCloseStatus.WaitForEvents : RdpCloseStatus.CanProceed;

    /// <summary>IMsTscAx <c>short Connected { get; }</c> (docs/rdp/mstscax-api.md).</summary>
    public RdpConnectionState GetConnectionState() => (RdpConnectionState)_client.Connected;

    public int GetExtendedDisconnectReason() => (int)_client.ExtendedDisconnectReason;

    public string GetErrorDescription(int reason, int extendedReason) =>
        _client.GetErrorDescription(unchecked((uint)reason), unchecked((uint)extendedReason)) ?? string.Empty;

    public void UpdateSessionDisplaySettings(RdpDisplayUpdate update) =>
        _client.UpdateSessionDisplaySettings(
            update.DesktopWidth,
            update.DesktopHeight,
            update.PhysicalWidthMm,
            update.PhysicalHeightMm,
            RdpConstants.OrientationLandscape,
            update.DesktopScaleFactor,
            update.DeviceScaleFactor);

    public bool Reconnect(uint width, uint height) =>
        _client.Reconnect(width, height) == ControlReconnectStatus.controlReconnectStarted;

    public void SetSmartSizing(bool enabled) => _client.AdvancedSettings9.SmartSizing = enabled;

    public void SetFullScreen(bool fullScreen) => _client.FullScreen = fullScreen;

    public void SendKeys(int[] scanCodes, bool[] keyUp)
    {
        ArgumentNullException.ThrowIfNull(scanCodes);
        ArgumentNullException.ThrowIfNull(keyUp);
        if (scanCodes.Length != keyUp.Length)
        {
            throw new ArgumentException("Scan codes and key states must have the same length.", nameof(keyUp));
        }

        var nonScriptable = (IMsRdpClientNonScriptable)_host.GetOcx()!;

        // One key per call: the interop declares the arrays as `ref bool` / `ref int`, and a VARIANT_BOOL by reference
        // is marshaled as a single copied value, so only the first element of an array would reach the control.
        for (var i = 0; i < scanCodes.Length; i++)
        {
            var up = keyUp[i];
            var code = scanCodes[i];
            nonScriptable.SendKeys(1, ref up, ref code);
        }
    }

    public void Focus() => _host.Focus();

    /// <summary>
    /// The monitor of the host panel. In a per-monitor DPI aware process (the App's manifest: PerMonitorV2)
    /// <see cref="Screen.Bounds"/> is in physical pixels and <see cref="Control.DeviceDpi"/> is the DPI of the monitor
    /// the window is on.
    /// </summary>
    public SessionDisplay GetMonitorDisplay()
    {
        var bounds = Screen.FromControl(_parent).Bounds;
        var scalePercent = (int)Math.Round(_parent.DeviceDpi * 100.0 / 96.0, MidpointRounding.AwayFromZero);
        return new SessionDisplay(bounds.Width, bounds.Height, scalePercent);
    }

    /// <summary>Sink first, then remove from the panel, then dispose (RDP-HOSTING-GUIDE §2-6). UI thread.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Release(_parent, _host);
    }

    private static void Release(Control parent, RdpAxHost host)
    {
        host.DisconnectSink();
        if (!parent.IsDisposed)
        {
            parent.Controls.Remove(host);
        }

        host.Dispose();
    }
}
