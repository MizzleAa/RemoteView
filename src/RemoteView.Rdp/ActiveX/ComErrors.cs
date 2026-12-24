using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RemoteView.Rdp.ActiveX;

/// <summary>Which exceptions a failed ActiveX call can surface as.</summary>
internal static class ComErrors
{
    /// <summary>
    /// True for failures of a COM call. Besides <see cref="COMException"/>, the runtime maps some HRESULTs to other
    /// types: E_INVALIDARG → <see cref="ArgumentException"/> (seen for MaxReconnectAttempts &gt; 200),
    /// E_NOTIMPL → <see cref="NotImplementedException"/> (seen for RedirectDirectX), E_NOINTERFACE →
    /// <see cref="InvalidCastException"/>, E_ACCESSDENIED → <see cref="UnauthorizedAccessException"/>. A released
    /// control throws <see cref="InvalidComObjectException"/>; an AxHost without its instance throws
    /// <see cref="AxHost.InvalidActiveXStateException"/>.
    /// </summary>
    public static bool IsComFailure(Exception exception) =>
        exception is ExternalException
            or InvalidComObjectException
            or ArgumentException
            or NotImplementedException
            or NotSupportedException
            or InvalidCastException
            or UnauthorizedAccessException
            or AxHost.InvalidActiveXStateException;
}
