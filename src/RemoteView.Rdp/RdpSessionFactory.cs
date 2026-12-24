using Microsoft.Extensions.Logging;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;
using RemoteView.Rdp.ActiveX;

namespace RemoteView.Rdp;

/// <summary>
/// Creates RDP sessions backed by the Windows RDP ActiveX (mstscax.dll). Register one instance in DI.
/// </summary>
public sealed class RdpSessionFactory : IRdpSessionFactory
{
    private readonly ICredentialProtector _protector;
    private readonly ILoggerFactory _loggerFactory;
    private readonly TimeProvider _timeProvider;
    private readonly IReadOnlyList<RdpClientClass> _clientClasses;

    /// <param name="protector">Decrypts stored passwords right before connecting.</param>
    /// <param name="loggerFactory">Logs go to the <c>RemoteView.Rdp.*</c> categories.</param>
    /// <param name="timeProvider">Clock and timers (connection time, resize debounce, close timeout). Defaults to the system clock.</param>
    public RdpSessionFactory(ICredentialProtector protector, ILoggerFactory loggerFactory, TimeProvider? timeProvider = null)
        : this(protector, loggerFactory, timeProvider ?? TimeProvider.System, RdpClientClass.DefaultOrder)
    {
    }

    /// <summary>Tests: a custom CLSID order (for example an unregistered class first, to exercise the fallback).</summary>
    internal RdpSessionFactory(
        ICredentialProtector protector,
        ILoggerFactory loggerFactory,
        TimeProvider timeProvider,
        IReadOnlyList<RdpClientClass> clientClasses)
    {
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(clientClasses);
        _protector = protector;
        _loggerFactory = loggerFactory;
        _timeProvider = timeProvider;
        _clientClasses = clientClasses;
    }

    /// <summary>
    /// Creates a session and its host control (<see cref="IRdpSessionView.HostControl"/>). Nothing connects until
    /// <see cref="IRdpSession.Connect"/>. Call on the UI (STA) thread: the session belongs to it from now on.
    /// </summary>
    public IRdpSession Create(ResolvedConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
        {
            throw new InvalidOperationException("RDP sessions must be created on the UI (STA) thread.");
        }

        var id = Guid.NewGuid();
        var panel = new RdpHostPanel(id, _loggerFactory.CreateLogger<RdpHostPanel>());
        var dispatcher = new ControlUiDispatcher(panel);
        var controlLogger = _loggerFactory.CreateLogger<RdpAxControl>();
        return new RdpSession(
            id,
            connection,
            panel,
            dispatcher,
            events => RdpAxControl.Create(panel, events, _clientClasses, controlLogger),
            _protector,
            _timeProvider,
            _loggerFactory.CreateLogger<RdpSession>());
    }
}
