namespace RemoteView.Core.Formats;

/// <summary>
/// The mRemoteNG <c>Node</c> attributes RemoteView reads (docs/plans/M4.md §4.6) and their inheritance flags.
/// The flag is <c>Inherit&lt;attribute&gt;</c>, except <c>ConnectToConsole</c> → <c>InheritUseConsoleSession</c> and
/// <c>Descr</c> → <c>InheritDescription</c>. <c>Hostname</c>, <c>StartProgram</c> and <c>StartProgramWorkDir</c> are not
/// inheritable in mRemoteNG.
/// </summary>
internal static class MremoteNgAttributes
{
    public const string Name = "Name";
    public const string Type = "Type";
    public const string Container = "Container";

    public const string Description = "Descr";
    public const string Hostname = "Hostname";
    public const string Protocol = "Protocol";
    public const string Port = "Port";

    public const string Username = "Username";
    public const string Domain = "Domain";
    public const string Password = "Password";
    public const string ExternalCredentialProvider = "ExternalCredentialProvider";

    public const string Resolution = "Resolution";
    public const string AutomaticResize = "AutomaticResize";
    public const string Colors = "Colors";

    public const string RedirectClipboard = "RedirectClipboard";
    public const string RedirectDiskDrives = "RedirectDiskDrives";
    public const string RedirectDiskDrivesCustom = "RedirectDiskDrivesCustom";
    public const string RedirectPrinters = "RedirectPrinters";
    public const string RedirectSmartCards = "RedirectSmartCards";
    public const string RedirectPorts = "RedirectPorts";
    public const string RedirectSound = "RedirectSound";
    public const string RedirectAudioCapture = "RedirectAudioCapture";
    public const string RedirectKeys = "RedirectKeys";

    public const string CacheBitmaps = "CacheBitmaps";
    public const string NetworkConnectionType = "NetworkConnectionType";

    public const string AuthenticationLevel = "RDPAuthenticationLevel";
    public const string UseCredSsp = "UseCredSsp";
    public const string ConnectToConsole = "ConnectToConsole";

    public const string GatewayUsageMethod = "RDGatewayUsageMethod";
    public const string GatewayHostname = "RDGatewayHostname";
    public const string GatewayUseConnectionCredentials = "RDGatewayUseConnectionCredentials";
    public const string GatewayUsername = "RDGatewayUsername";
    public const string GatewayPassword = "RDGatewayPassword";
    public const string GatewayDomain = "RDGatewayDomain";

    public const string StartProgram = "StartProgram";
    public const string StartProgramWorkDir = "StartProgramWorkDir";
    public const string LoadBalanceInfo = "LoadBalanceInfo";
    public const string UseRestrictedAdmin = "UseRestrictedAdmin";
    public const string UseRcg = "UseRCG";
    public const string PreExtApp = "PreExtApp";
    public const string PostExtApp = "PostExtApp";
    public const string SoundQuality = "SoundQuality";
    public const string MinutesToIdleTimeout = "RDPMinutesToIdleTimeout";

    /// <summary>Attributes that only produce an "option not supported" warning when set (§4.6, "경고만").</summary>
    public static IReadOnlyList<string> WarningOnly { get; } =
    [
        StartProgram, StartProgramWorkDir, LoadBalanceInfo, UseRestrictedAdmin, UseRcg, PreExtApp, PostExtApp, SoundQuality, MinutesToIdleTimeout,
    ];

    /// <summary>Every mapped value attribute and its inheritance flag (null = not inheritable).</summary>
    public static IReadOnlyDictionary<string, string?> InheritFlags { get; } = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
    {
        [Description] = "InheritDescription",
        [Hostname] = null,
        [Protocol] = "InheritProtocol",
        [Port] = "InheritPort",
        [Username] = "InheritUsername",
        [Domain] = "InheritDomain",
        [Password] = "InheritPassword",
        [ExternalCredentialProvider] = "InheritExternalCredentialProvider",
        [Resolution] = "InheritResolution",
        [AutomaticResize] = "InheritAutomaticResize",
        [Colors] = "InheritColors",
        [RedirectClipboard] = "InheritRedirectClipboard",
        [RedirectDiskDrives] = "InheritRedirectDiskDrives",
        [RedirectDiskDrivesCustom] = "InheritRedirectDiskDrivesCustom",
        [RedirectPrinters] = "InheritRedirectPrinters",
        [RedirectSmartCards] = "InheritRedirectSmartCards",
        [RedirectPorts] = "InheritRedirectPorts",
        [RedirectSound] = "InheritRedirectSound",
        [RedirectAudioCapture] = "InheritRedirectAudioCapture",
        [RedirectKeys] = "InheritRedirectKeys",
        [CacheBitmaps] = "InheritCacheBitmaps",
        [NetworkConnectionType] = "InheritNetworkConnectionType",
        [AuthenticationLevel] = "InheritRDPAuthenticationLevel",
        [UseCredSsp] = "InheritUseCredSsp",
        [ConnectToConsole] = "InheritUseConsoleSession",
        [GatewayUsageMethod] = "InheritRDGatewayUsageMethod",
        [GatewayHostname] = "InheritRDGatewayHostname",
        [GatewayUseConnectionCredentials] = "InheritRDGatewayUseConnectionCredentials",
        [GatewayUsername] = "InheritRDGatewayUsername",
        [GatewayPassword] = "InheritRDGatewayPassword",
        [GatewayDomain] = "InheritRDGatewayDomain",
        [StartProgram] = null,
        [StartProgramWorkDir] = null,
        [LoadBalanceInfo] = "InheritLoadBalanceInfo",
        [UseRestrictedAdmin] = "InheritUseRestrictedAdmin",
        [UseRcg] = "InheritUseRCG",
        [PreExtApp] = "InheritPreExtApp",
        [PostExtApp] = "InheritPostExtApp",
        [SoundQuality] = "InheritSoundQuality",
        [MinutesToIdleTimeout] = "InheritRDPMinutesToIdleTimeout",
    };

    /// <summary>
    /// The names <see cref="MremoteNgXml.ReadNodes"/> keeps, in their canonical spelling (value attributes and flags,
    /// without <c>Name</c> and <c>Type</c>, which become <see cref="MremoteNgNode"/> properties).
    /// </summary>
    public static IReadOnlyDictionary<string, string> Whitelist { get; } = BuildWhitelist();

    private static Dictionary<string, string> BuildWhitelist()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (attribute, flag) in InheritFlags)
        {
            names[attribute] = attribute;
            if (flag is not null)
            {
                names[flag] = flag;
            }
        }

        return names;
    }
}
