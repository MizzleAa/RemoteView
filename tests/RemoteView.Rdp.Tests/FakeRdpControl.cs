using System.Runtime.InteropServices;
using RemoteView.Core.Sessions;
using RemoteView.Rdp.ActiveX;
using RemoteView.Rdp.Settings;

namespace RemoteView.Rdp.Tests;

/// <summary>
/// In-memory <see cref="IRdpControl"/> that records calls; the test raises the ActiveX events itself. Getters
/// (connection state, disconnect reason, description, monitor) are not recorded in <see cref="Calls"/>.
/// </summary>
internal sealed class FakeRdpControl : IRdpControl
{
    public const string GenericDescription = "generic internal error";

    /// <summary>E_FAIL, as the real control returns for Disconnect() without a connection.</summary>
    public static COMException Failure => new("Unspecified error", unchecked((int)0x80004005));

    public string ClassName { get; init; } = "FakeRdpClient";

    public List<string> Calls { get; } = [];

    public RdpConnectPlan? LastPlan { get; private set; }

    /// <summary>The password the applier would have set (taken from the plan like the real applier does).</summary>
    public string? AppliedPassword { get; private set; }

    public bool ApplyResult { get; set; } = true;

    public Exception? ConnectException { get; set; }

    /// <summary>
    /// Thrown by <see cref="Disconnect"/> when set; the failure leaves <see cref="ConnectionState"/> at
    /// <see cref="ConnectionStateWhenDisconnectFails"/>.
    /// </summary>
    public Exception? DisconnectException { get; set; }

    /// <summary>
    /// <see cref="ConnectionState"/> after a failed <see cref="Disconnect"/>. NotConnected (default) is the documented
    /// failure: the control has no connection, so no OnDisconnected follows. Connected models a control that is already
    /// ending the connection by itself (E_FAIL after OnConfirmClose on a real server, 2026-12-19): the event still comes.
    /// </summary>
    public RdpConnectionState ConnectionStateWhenDisconnectFails { get; set; } = RdpConnectionState.NotConnected;

    public RdpCloseStatus CloseStatus { get; set; } = RdpCloseStatus.CanProceed;

    /// <summary>Runs inside <see cref="RequestClose"/> before it returns (for example to raise OnConfirmClose there).</summary>
    public Action? DuringRequestClose { get; set; }

    /// <summary>
    /// IMsTscAx.Connected as the fake models it: <see cref="Connect"/> makes it Connecting, a successful
    /// <see cref="Disconnect"/> NotConnected, a failed one <see cref="ConnectionStateWhenDisconnectFails"/>. Tests set it
    /// to model a control that ignores Disconnect() or has already dropped the connection.
    /// </summary>
    public RdpConnectionState ConnectionState { get; set; }

    /// <summary>Thrown by <see cref="GetConnectionState"/> when set (a failing COM getter).</summary>
    public Exception? ConnectionStateException { get; set; }

    /// <summary>The monitor <see cref="GetMonitorDisplay"/> reports.</summary>
    public SessionDisplay MonitorDisplay { get; set; } = new(1920, 1080, 100);

    /// <summary>Thrown by <see cref="GetMonitorDisplay"/> when set.</summary>
    public Exception? MonitorDisplayException { get; set; }

    public int ExtendedReason { get; set; }

    /// <summary>Thrown by <see cref="GetExtendedDisconnectReason"/> when set (a failing COM getter).</summary>
    public Exception? ExtendedReasonException { get; set; }

    /// <summary>GetErrorDescription; (0, 0) returns the generic text like Windows does.</summary>
    public Func<int, int, string> Description { get; set; } =
        (reason, extended) => reason == 0 && extended == 0 ? GenericDescription : $"description {reason}/{extended}";

    public Exception? UpdateDisplayException { get; set; }

    /// <summary>Reconnect(w, h) result; null throws.</summary>
    public bool? ReconnectResult { get; set; } = true;

    public List<RdpDisplayUpdate> DisplayUpdates { get; } = [];

    public List<(uint Width, uint Height)> Reconnects { get; } = [];

    public bool? SmartSizing { get; private set; }

    public bool? FullScreen { get; private set; }

    public List<(int ScanCode, bool KeyUp)> Keys { get; } = [];

    public int FocusCount { get; private set; }

    public bool Disposed { get; private set; }

    public int Count(string call) => Calls.Count(c => c == call);

    public bool Apply(RdpConnectPlan plan)
    {
        Calls.Add(nameof(Apply));
        LastPlan = plan;
        AppliedPassword = plan.Password?.Take();
        return ApplyResult;
    }

    public void Connect()
    {
        Calls.Add(nameof(Connect));
        if (ConnectException is not null)
        {
            throw ConnectException;
        }

        ConnectionState = RdpConnectionState.Connecting;
    }

    public void Disconnect()
    {
        Calls.Add(nameof(Disconnect));
        if (DisconnectException is not null)
        {
            ConnectionState = ConnectionStateWhenDisconnectFails;
            throw DisconnectException;
        }

        ConnectionState = RdpConnectionState.NotConnected;
    }

    public RdpCloseStatus RequestClose()
    {
        Calls.Add(nameof(RequestClose));
        DuringRequestClose?.Invoke();
        return CloseStatus;
    }

    public RdpConnectionState GetConnectionState() => ConnectionStateException is { } failure ? throw failure : ConnectionState;

    public int GetExtendedDisconnectReason() => ExtendedReasonException is { } failure ? throw failure : ExtendedReason;

    public string GetErrorDescription(int reason, int extendedReason) => Description(reason, extendedReason);

    public void UpdateSessionDisplaySettings(RdpDisplayUpdate update)
    {
        Calls.Add(nameof(UpdateSessionDisplaySettings));
        if (UpdateDisplayException is not null)
        {
            throw UpdateDisplayException;
        }

        DisplayUpdates.Add(update);
    }

    public bool Reconnect(uint width, uint height)
    {
        Calls.Add(nameof(Reconnect));
        if (ReconnectResult is not { } started)
        {
            throw Failure;
        }

        Reconnects.Add((width, height));
        return started;
    }

    public void SetSmartSizing(bool enabled)
    {
        Calls.Add(nameof(SetSmartSizing));
        SmartSizing = enabled;
    }

    public void SetFullScreen(bool fullScreen)
    {
        Calls.Add(nameof(SetFullScreen));
        FullScreen = fullScreen;
    }

    public void SendKeys(int[] scanCodes, bool[] keyUp)
    {
        Calls.Add(nameof(SendKeys));
        Keys.AddRange(scanCodes.Zip(keyUp));
    }

    public void Focus()
    {
        Calls.Add(nameof(Focus));
        FocusCount++;
    }

    public SessionDisplay GetMonitorDisplay() => MonitorDisplayException is { } failure ? throw failure : MonitorDisplay;

    public void Dispose()
    {
        Calls.Add(nameof(Dispose));
        Disposed = true;
    }
}
