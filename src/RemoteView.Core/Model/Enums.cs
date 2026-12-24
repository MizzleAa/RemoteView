namespace RemoteView.Core.Model;

/// <summary>How the remote credentials are obtained.</summary>
public enum CredentialMode
{
    /// <summary>User name, domain and password stored on the connection (or inherited group).</summary>
    Direct = 0,

    /// <summary>Windows asks for the credentials when connecting.</summary>
    Prompt = 1,

    /// <summary>
    /// A shared <see cref="CredentialProfile"/> (<see cref="CredentialsSettings.ProfileId"/>, M4, schema 2). Resolving a
    /// connection expands it to <see cref="Direct"/> with the profile's values, or to <see cref="Prompt"/> when the
    /// profile no longer exists.
    /// </summary>
    Profile = 2,
}

/// <summary>How the remote desktop size is chosen.</summary>
public enum DisplaySizeMode
{
    /// <summary>Follow the pane size (default).</summary>
    FitToPane = 0,

    /// <summary>Use <see cref="DisplaySettings.Width"/> x <see cref="DisplaySettings.Height"/>.</summary>
    Fixed = 1,
}

/// <summary>Color depth in bits per pixel. The numeric value is the ActiveX <c>ColorDepth</c> / .rdp <c>session bpp</c> value.</summary>
public enum ColorDepth
{
    Bpp15 = 15,
    Bpp16 = 16,
    Bpp24 = 24,
    Bpp32 = 32,
}

/// <summary>What happens when the pane size changes.</summary>
public enum ResizeMode
{
    /// <summary>Dynamic resolution (falls back to smart sizing when the server does not support it).</summary>
    Dynamic = 0,

    /// <summary>Scale the remote image.</summary>
    SmartSizing = 1,

    /// <summary>Keep the remote size.</summary>
    None = 2,
}

/// <summary>Local drive redirection. (Selected drives are added later.)</summary>
public enum DriveRedirection
{
    None = 0,
    All = 1,
}

/// <summary>Remote audio playback. Values match ActiveX <c>AudioRedirectionMode</c> / .rdp <c>audiomode</c>.</summary>
public enum AudioPlayback
{
    /// <summary>Play on this computer.</summary>
    Local = 0,

    /// <summary>Play on the remote computer.</summary>
    Remote = 1,

    /// <summary>Do not play.</summary>
    None = 2,
}

/// <summary>Where Windows key combinations apply. Values match ActiveX <c>KeyboardHookMode</c> / .rdp <c>keyboardhook</c>.</summary>
public enum KeyboardHook
{
    Local = 0,
    Remote = 1,
    FullScreenOnly = 2,
}

/// <summary>Network connection type. Values match .rdp <c>connection type</c> (CONNECTION_TYPE_*).</summary>
public enum NetworkConnectionType
{
    Modem = 1,
    LowSpeedBroadband = 2,
    Satellite = 3,
    HighSpeedBroadband = 4,
    Wan = 5,
    Lan = 6,
    AutoDetect = 7,
}

/// <summary>Server authentication. Values match ActiveX <c>AuthenticationLevel</c> / .rdp <c>authentication level</c>.</summary>
public enum ServerAuthentication
{
    /// <summary>Connect without warning.</summary>
    Connect = 0,

    /// <summary>Do not connect.</summary>
    DoNotConnect = 1,

    /// <summary>Warn and let the user decide (mstsc default).</summary>
    Warn = 2,
}

/// <summary>RD Gateway usage (model only in the MVP; UI in M5).</summary>
public enum GatewayUsage
{
    None = 0,
    Always = 1,
    Detect = 2,
}

/// <summary>Which credentials the RD Gateway uses.</summary>
public enum GatewayCredentials
{
    SameAsRemote = 0,
    Separate = 1,
    Prompt = 2,
}

/// <summary>Settings groups that are inherited as a whole.</summary>
public enum SettingsGroup
{
    Credentials,
    Display,
    Resources,
    Experience,
    Security,
    Gateway,
}

/// <summary>
/// The kind of a connection (GR-01, schema 3). It is chosen when the connection is created and never changes
/// (<c>ConnectionCatalog.Update</c> rejects a change). JSON <c>"rdp"</c> | <c>"googleRemote"</c>; a node without it is RDP.
/// </summary>
public enum ConnectionProtocol
{
    /// <summary>Windows Remote Desktop through the RDP ActiveX.</summary>
    Rdp = 0,

    /// <summary>Google Remote Desktop (the Chrome Remote Desktop web client, ADR-0006).</summary>
    GoogleRemote = 1,
}

/// <summary>
/// How a Google Remote connection opens (GR-02, GR-03). JSON <c>"browser"</c> | <c>"inApp"</c>. As a stored setting
/// (<see cref="GoogleRemoteSettings.Launch"/>, <see cref="AppSettings.GoogleRemoteDefaultLaunch"/>) the app no longer reads
/// it: since the user decision of 2026-12-21 ("항상 앱 안", docs/plans/GR.md §9) every connection opens in the app, and
/// the stored value is kept as it is for older builds. A session's own <c>IGoogleRemoteSession.Launch</c> says how that
/// session opened.
/// </summary>
public enum GoogleRemoteLaunch
{
    /// <summary>
    /// (A) A browser window: Edge or Chrome in app mode (<c>--app=</c>) with the user's usual profile — the emergency
    /// "브라우저로 열기" of an in-app session, this time only. Stored, it is an older build's default (that connection opens
    /// in the app all the same).
    /// </summary>
    Browser = 0,

    /// <summary>(B) Inside RemoteView with WebView2 (GR-03): how every Google Remote connection opens, and what the app stores.</summary>
    InApp = 1,
}

/// <summary>
/// The browser an older build chose for Google Remote browser windows (GR-07, D16). JSON <c>"auto"</c> | <c>"edge"</c> |
/// <c>"chrome"</c>. A stored value the app no longer reads (docs/plans/GR.md §9): there is no browser setting since
/// 2026-12-21, and the emergency browser window always picks one the <see cref="Auto"/> way.
/// </summary>
public enum BrowserPreference
{
    /// <summary>The default https handler when it is Edge or Chrome, otherwise Chrome, then Edge.</summary>
    Auto = 0,

    /// <summary>Microsoft Edge only (an older build: missing = an error, no fallback to Chrome).</summary>
    Edge = 1,

    /// <summary>Google Chrome only (an older build: missing = an error, no fallback to Edge).</summary>
    Chrome = 2,
}
