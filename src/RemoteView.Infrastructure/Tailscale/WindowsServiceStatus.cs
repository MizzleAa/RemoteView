using System.Runtime.InteropServices;

namespace RemoteView.Infrastructure.Tailscale;

/// <summary>Whether a Windows service runs, as far as this user may ask.</summary>
internal enum ServiceRunState
{
    /// <summary>The service could not be opened (missing, or this user may not query it).</summary>
    Unknown,

    /// <summary>Running, starting or continuing.</summary>
    Running,

    /// <summary>Stopped, stopping, paused or pausing.</summary>
    NotRunning,
}

/// <summary>The state of a Windows service (test seam). Read-only; never throws.</summary>
internal interface IServiceStatusReader
{
    ServiceRunState GetState(string serviceName);
}

/// <summary>
/// Asks the service control manager, read-only: <c>OpenSCManagerW(SC_MANAGER_CONNECT)</c> →
/// <c>OpenServiceW(SERVICE_QUERY_STATUS)</c> → <c>QueryServiceStatus</c>; both handles are always closed. Any failure to
/// open (no such service, access denied) is <see cref="ServiceRunState.Unknown"/>. <c>ServiceController</c> is not used:
/// it is a NuGet package, not part of the shared framework (docs/plans/VPN.md D12).
/// </summary>
internal sealed partial class WindowsServiceStatus : IServiceStatusReader
{
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;

    private const uint ServiceStopped = 1;
    private const uint ServiceStartPending = 2;
    private const uint ServiceStopPending = 3;
    private const uint ServiceRunning = 4;
    private const uint ServiceContinuePending = 5;
    private const uint ServicePausePending = 6;
    private const uint ServicePaused = 7;

    public ServiceRunState GetState(string serviceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        try
        {
            var manager = OpenSCManagerW(null, null, ScManagerConnect);
            if (manager == 0)
            {
                return ServiceRunState.Unknown;
            }

            try
            {
                var service = OpenServiceW(manager, serviceName, ServiceQueryStatus);
                if (service == 0)
                {
                    return ServiceRunState.Unknown;
                }

                try
                {
                    return Query(service);
                }
                finally
                {
                    _ = CloseServiceHandle(service);
                }
            }
            finally
            {
                _ = CloseServiceHandle(manager);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return ServiceRunState.Unknown;
        }
    }

    /// <summary>SERVICE_STATUS.dwCurrentState → run state (docs/plans/VPN.md §5.3).</summary>
    internal static ServiceRunState FromCurrentState(uint currentState) => currentState switch
    {
        ServiceRunning or ServiceStartPending or ServiceContinuePending => ServiceRunState.Running,
        ServiceStopped or ServiceStopPending or ServicePaused or ServicePausePending => ServiceRunState.NotRunning,
        _ => ServiceRunState.Unknown,
    };

    /// <summary>SERVICE_STATUS is seven DWORDs; <c>dwCurrentState</c> is the second.</summary>
    private static unsafe ServiceRunState Query(nint service)
    {
        var status = stackalloc uint[7];
        return QueryServiceStatus(service, status) ? FromCurrentState(status[1]) : ServiceRunState.Unknown;
    }

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint OpenServiceW(nint manager, string serviceName, uint desiredAccess);

    [LibraryImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryServiceStatus(nint service, uint* status);

    [LibraryImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(nint handle);
}
