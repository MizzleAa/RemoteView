using System.Globalization;
using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Formats;

/// <summary>
/// One decrypted mRemoteNG password, protected right after decryption (the plaintext is not kept).
/// <paramref name="Fingerprint"/> lets the mapper tell equal passwords apart without the plaintext (for example a keyed
/// hash made for one import). An empty password has no <paramref name="Protected"/> value.
/// </summary>
/// <param name="Protected">The password protected with <c>ICredentialProtector</c>, or null for an empty password.</param>
/// <param name="Fingerprint">Equal for equal passwords within one import; never shown or stored.</param>
public sealed record MremoteNgSecret(ProtectedSecret? Protected, string Fingerprint)
{
    /// <summary>An empty password (no password).</summary>
    public static MremoteNgSecret Empty { get; } = new(null, string.Empty);

    public bool IsEmpty => Protected is null;

    public override string ToString() => $"MremoteNgSecret {{ {ProtectedSecret.Mask} }}";
}

/// <summary>Inputs of <see cref="MremoteNgMapper.Map"/>.</summary>
/// <param name="Inherited">What the top-level nodes inherit where they will be added (groups equal to it are not stored).</param>
/// <param name="ConfVersion">The file's format version (decides defaults of attributes older files do not have).</param>
/// <param name="FindSecret">
/// An encrypted attribute value (one of <see cref="MremoteNgMapper.RequiredSecrets"/>) → its protected password, or
/// null when it could not be decrypted. The Infrastructure importer decrypts and protects them in parallel beforehand.
/// </param>
public sealed record MremoteNgMapOptions(InheritedSettings Inherited, decimal ConfVersion, Func<string, MremoteNgSecret?> FindSecret);

/// <summary>
/// Maps a mRemoteNG node tree to an <see cref="ImportPlan"/> (CM-09, docs/plans/M4.md §4.6 and D5). Pure: no IO, no
/// decryption. For every node, top-down, the mRemoteNG effective value of each attribute is resolved (an
/// <c>Inherit*</c> flag takes the parent container's effective value; top-level nodes do not inherit), turned into
/// RemoteView groups, and each group equal to what the node inherits at its place in the plan is left null (D5b).
/// Only RDP connections are imported; folders without one are not created (D5d).
/// </summary>
public static class MremoteNgMapper
{
    /// <summary>The name of a folder without a name, and of nameless items in issue paths.</summary>
    public const string UnnamedName = "(이름 없음)";

    /// <summary>Separates names in <see cref="ImportIssue.Path"/>.</summary>
    public const string PathSeparator = " / ";

    /// <summary>Longest protocol name kept in a <see cref="ImportIssueKind.NotRdp"/> detail.</summary>
    private const int MaxDetailLength = 32;

    /// <summary>Scheme of the comparison-only stand-in for a password (never stored).</summary>
    private const string FingerprintScheme = "mremoteng-fingerprint";

    private static readonly string[] AttributeNames = [.. MremoteNgAttributes.InheritFlags.Keys];

    private static readonly Dictionary<string, int> AttributeIndex = AttributeNames
        .Select((name, index) => (name, index))
        .ToDictionary(pair => pair.name, pair => pair.index, StringComparer.OrdinalIgnoreCase);

    /// <summary>The mRemoteNG attributes groups are compared by (D5c: partly inherited groups are reported).</summary>
    private static readonly Dictionary<SettingsGroup, string[]> GroupAttributes = new()
    {
        [SettingsGroup.Credentials] = [MremoteNgAttributes.Username, MremoteNgAttributes.Domain, MremoteNgAttributes.Password],
        [SettingsGroup.Display] = [MremoteNgAttributes.Resolution, MremoteNgAttributes.AutomaticResize, MremoteNgAttributes.Colors],
        [SettingsGroup.Resources] =
        [
            MremoteNgAttributes.RedirectClipboard, MremoteNgAttributes.RedirectDiskDrives, MremoteNgAttributes.RedirectPrinters,
            MremoteNgAttributes.RedirectSmartCards, MremoteNgAttributes.RedirectPorts, MremoteNgAttributes.RedirectSound,
            MremoteNgAttributes.RedirectAudioCapture, MremoteNgAttributes.RedirectKeys,
        ],
        [SettingsGroup.Experience] = [MremoteNgAttributes.CacheBitmaps, MremoteNgAttributes.NetworkConnectionType],
        [SettingsGroup.Security] = [MremoteNgAttributes.AuthenticationLevel, MremoteNgAttributes.UseCredSsp, MremoteNgAttributes.ConnectToConsole],
        [SettingsGroup.Gateway] =
        [
            MremoteNgAttributes.GatewayUsageMethod, MremoteNgAttributes.GatewayHostname, MremoteNgAttributes.GatewayUseConnectionCredentials,
            MremoteNgAttributes.GatewayUsername, MremoteNgAttributes.GatewayPassword, MremoteNgAttributes.GatewayDomain,
        ],
    };

    /// <summary>The encrypted attributes RemoteView imports: "Password", "RDGatewayPassword".</summary>
    public static IReadOnlyList<string> SecretAttributes { get; } = [MremoteNgAttributes.Password, MremoteNgAttributes.GatewayPassword];

    /// <summary>
    /// The distinct encrypted values (of <see cref="SecretAttributes"/>) that <see cref="Map"/> looks up: the effective
    /// passwords of the folders and RDP connections that will be imported. Passwords of skipped items (for example SSH
    /// connections) and values hidden by inheritance are not included, so they are never decrypted.
    /// </summary>
    public static IReadOnlyCollection<string> RequiredSecrets(IReadOnlyList<MremoteNgNode> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var values = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<Item>(Analyze(roots));
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            if (!item.Emit)
            {
                continue;
            }

            if (CredentialSecretValue(item) is { } password)
            {
                values.Add(password);
            }

            if (GatewaySecretValue(item) is { } gatewayPassword)
            {
                values.Add(gatewayPassword);
            }

            foreach (var child in item.Children)
            {
                stack.Push(child);
            }
        }

        return values;
    }

    /// <summary>
    /// Builds the plan: folders and RDP connections in pre-order with new ids, issues in file order (a
    /// <see cref="ImportIssueKind.NewerFormat"/> warning first when ConfVersion is above 2.9).
    /// </summary>
    public static ImportPlan Map(IReadOnlyList<MremoteNgNode> roots, MremoteNgMapOptions options)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Inherited);
        ArgumentNullException.ThrowIfNull(options.FindSecret);

        var context = new MapContext(options);
        if (options.ConfVersion > MremoteNgHeader.NewestKnownVersion)
        {
            context.Issues.Add(new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.NewerFormat, string.Empty));
        }

        var order = 0;
        foreach (var item in Analyze(roots))
        {
            Visit(context, item, parentId: null, ref order, options.Inherited.Values);
        }

        return new ImportPlan(ImportSource.MremoteNg, context.Nodes, context.Issues, context.SecretsImported);
    }

    // ---- Analysis: effective values, classification ---------------------------------------------------------------

    private static List<Item> Analyze(IReadOnlyList<MremoteNgNode> roots)
    {
        var items = new List<Item>(roots.Count);
        foreach (var root in roots)
        {
            if (root is not null)
            {
                items.Add(Build(root, parent: null, parentPath: string.Empty));
            }
        }

        return items;
    }

    private static Item Build(MremoteNgNode node, Item? parent, string parentPath)
    {
        // mRemoteNG: InheritanceActive = the node's parent is a container, not the root (top-level nodes never inherit).
        var inheritanceActive = parent is not null;
        var values = new string?[AttributeNames.Length];
        var inherited = new bool[AttributeNames.Length];
        for (var i = 0; i < AttributeNames.Length; i++)
        {
            var flag = MremoteNgAttributes.InheritFlags[AttributeNames[i]];
            if (inheritanceActive && flag is not null && MremoteNgXml.ParseBool(node.Get(flag)))
            {
                values[i] = parent!.Values[i];
                inherited[i] = true;
            }
            else
            {
                values[i] = node.Get(AttributeNames[i]);
            }
        }

        var item = new Item(node, values, inherited);
        if (node.IsContainer)
        {
            item.Name = Clean(node.Name) ?? UnnamedName;
            item.Path = Join(parentPath, item.Name);
            foreach (var child in node.Children)
            {
                if (child is not null)
                {
                    var built = Build(child, item, item.Path);
                    item.Children.Add(built);
                    item.Emit |= built.Emit;
                }
            }

            return item;
        }

        Classify(item);
        item.Path = Join(parentPath, item.Name);
        return item;
    }

    /// <summary>Decides whether a connection is imported (RDP with a valid host) and resolves its name, host and port.</summary>
    private static void Classify(Item item)
    {
        var name = Clean(item.Source.Name);
        var hostname = Clean(item.Get(MremoteNgAttributes.Hostname));
        item.Name = name ?? hostname ?? UnnamedName;

        var protocol = Clean(item.Get(MremoteNgAttributes.Protocol));
        if (!IsRdp(protocol))
        {
            item.SkipKind = ImportIssueKind.NotRdp;
            item.SkipDetail = protocol!.Length > MaxDetailLength ? protocol[..MaxDetailLength] : protocol;
            return;
        }

        if (hostname is null)
        {
            item.SkipKind = ImportIssueKind.MissingHost;
            return;
        }

        string host;
        int? explicitPort = null;
        if (HostAddressParser.IsValidHost(hostname))
        {
            host = hostname;
        }
        else if (HostAddressParser.TryParse(hostname, out var address))
        {
            // "host:port" or "[v6]:port" in the host field: that port wins over the Port attribute ("[v6]" alone has none).
            host = address.Host;
            explicitPort = HasExplicitPort(hostname) ? address.Port : null;
        }
        else
        {
            item.SkipKind = ImportIssueKind.InvalidHost;
            return;
        }

        item.Host = host;
        if (explicitPort is int port)
        {
            item.Port = port;
        }
        else
        {
            (item.Port, item.PortReset) = ReadPort(item.Get(MremoteNgAttributes.Port));
        }

        item.Name = name ?? HostAddressParser.Format(host, item.Port);
        item.Emit = true;
    }

    /// <summary>Missing, not a number or 0 → 3389 (mRemoteNG reads 0). Out of range → 3389 and a warning.</summary>
    private static (int Port, bool Reset) ReadPort(string? value)
    {
        if (!int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) || port == 0)
        {
            return (ConnectionNode.DefaultPort, false);
        }

        return HostAddressParser.IsValidPort(port) ? (port, false) : (ConnectionNode.DefaultPort, true);
    }

    /// <summary>True when the address carries a port: <c>host:port</c> or <c>[v6]:port</c> (a bare IPv6 address has none).</summary>
    private static bool HasExplicitPort(string address)
    {
        if (address.StartsWith('['))
        {
            return address.Contains("]:", StringComparison.Ordinal);
        }

        var first = address.IndexOf(':', StringComparison.Ordinal);
        return first >= 0 && first == address.LastIndexOf(':');
    }

    /// <summary>Protocol missing, "RDP" or "0" (the first ProtocolType value) is RDP.</summary>
    private static bool IsRdp(string? protocol) =>
        protocol is null || string.Equals(protocol, "RDP", StringComparison.OrdinalIgnoreCase) || protocol == "0";

    // ---- Mapping -------------------------------------------------------------------------------------------------

    private static void Visit(MapContext context, Item item, Guid? parentId, ref int order, SettingsSet inherited)
    {
        if (!item.Source.IsContainer)
        {
            if (item.SkipKind is { } kind)
            {
                context.Issues.Add(new ImportIssue(ImportIssueSeverity.Skipped, kind, item.Path, item.SkipDetail));
            }
            else
            {
                EmitConnection(context, item, parentId, order++, inherited);
            }

            return;
        }

        if (!item.Emit)
        {
            context.Issues.Add(new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.EmptyFolderOmitted, item.Path));
            ReportSkipped(context, item.Children);
            return;
        }

        var (settings, compare) = MapGroups(context, item, inherited, warn: false);
        var folder = new FolderNode { Id = Guid.NewGuid(), ParentId = parentId, Name = item.Name, Order = order++, Settings = settings };
        context.Nodes.Add(folder);

        var childOrder = 0;
        foreach (var child in item.Children)
        {
            Visit(context, child, folder.Id, ref childOrder, compare);
        }
    }

    /// <summary>The items of an omitted folder: its connections were all skipped; nested folders are covered by it.</summary>
    private static void ReportSkipped(MapContext context, List<Item> items)
    {
        foreach (var item in items)
        {
            if (item.Source.IsContainer)
            {
                ReportSkipped(context, item.Children);
            }
            else if (item.SkipKind is { } kind)
            {
                context.Issues.Add(new ImportIssue(ImportIssueSeverity.Skipped, kind, item.Path, item.SkipDetail));
            }
        }
    }

    private static void EmitConnection(MapContext context, Item item, Guid? parentId, int order, SettingsSet inherited)
    {
        if (item.PortReset)
        {
            context.Issues.Add(Warning(ImportIssueKind.PortReset, item.Path));
        }

        var (settings, _) = MapGroups(context, item, inherited, warn: true);
        foreach (var attribute in MremoteNgAttributes.WarningOnly)
        {
            if (IsUnsupportedOptionSet(attribute, item.Get(attribute)))
            {
                context.Issues.Add(Warning(ImportIssueKind.OptionNotSupported, item.Path, attribute));
            }
        }

        context.Nodes.Add(new ConnectionNode
        {
            Id = Guid.NewGuid(),
            ParentId = parentId,
            Name = item.Name,
            Order = order,
            Host = item.Host!,
            Port = item.Port,
            Description = Clean(item.Get(MremoteNgAttributes.Description)),
            Settings = settings,
        });
    }

    /// <summary>
    /// Maps every group of <paramref name="item"/> and folds it against <paramref name="inherited"/> (comparison values:
    /// passwords as fingerprints). Returns the node's overrides (real protected passwords) and what its children
    /// inherit. Value warnings are reported for connections only (a folder's values reach its children, which report them).
    /// </summary>
    private static (SettingsOverrides Settings, SettingsSet ChildInherited) MapGroups(MapContext context, Item item, SettingsSet inherited, bool warn)
    {
        var issues = warn ? context.Issues : null;
        var (credentials, credentialsCompare) = MapCredentials(context, item, issues);
        var display = MapDisplay(context, item, inherited.Display, issues);
        var resources = MapResources(context, item, issues);
        var experience = MapExperience(item, inherited.Experience);
        var security = MapSecurity(context, item);
        var (gateway, gatewayCompare) = MapGateway(context, item, inherited.Gateway, issues);

        var settings = new SettingsOverrides
        {
            Credentials = Fold(context, item, SettingsGroup.Credentials, credentialsCompare, inherited.Credentials) ? null : Own(context, credentials),
            Display = Fold(context, item, SettingsGroup.Display, display, inherited.Display) ? null : display,
            Resources = Fold(context, item, SettingsGroup.Resources, resources, inherited.Resources) ? null : resources,
            Experience = Fold(context, item, SettingsGroup.Experience, experience, inherited.Experience) ? null : experience,
            Security = Fold(context, item, SettingsGroup.Security, security, inherited.Security) ? null : security,
            Gateway = Fold(context, item, SettingsGroup.Gateway, gatewayCompare, inherited.Gateway) ? null : Own(context, gateway),
        };

        var childInherited = new SettingsSet
        {
            Credentials = settings.Credentials is null ? inherited.Credentials : credentialsCompare,
            Display = settings.Display ?? inherited.Display,
            Resources = settings.Resources ?? inherited.Resources,
            Experience = settings.Experience ?? inherited.Experience,
            Security = settings.Security ?? inherited.Security,
            Gateway = settings.Gateway is null ? inherited.Gateway : gatewayCompare,
        };
        return (settings, childInherited);
    }

    /// <summary>
    /// D5b: true when the group equals what the node inherits (it is left null). Otherwise, when the node partly inherited
    /// the group's attributes in mRemoteNG, it is reported (D5c): the inherited part no longer follows the folder.
    /// </summary>
    private static bool Fold<T>(MapContext context, Item item, SettingsGroup group, T value, T inherited)
        where T : class, IEquatable<T>
    {
        if (value.Equals(inherited))
        {
            return true;
        }

        var names = GroupAttributes[group];
        var inheritedCount = names.Count(item.IsInherited);
        if (inheritedCount > 0 && inheritedCount < names.Length)
        {
            context.Issues.Add(Warning(ImportIssueKind.PartialInheritancePinned, item.Path, group.ToString()));
        }

        return false;
    }

    private static CredentialsSettings Own(MapContext context, CredentialsSettings credentials)
    {
        if (credentials.Password is not null)
        {
            context.SecretsImported++;
        }

        return credentials;
    }

    private static GatewaySettings Own(MapContext context, GatewaySettings gateway)
    {
        if (gateway.Password is not null)
        {
            context.SecretsImported++;
        }

        return gateway;
    }

    private static (CredentialsSettings Value, CredentialsSettings Compare) MapCredentials(MapContext context, Item item, List<ImportIssue>? issues)
    {
        MremoteNgSecret? secret = null;
        if (UsesExternalCredentials(item))
        {
            issues?.Add(Warning(ImportIssueKind.PasswordNotImported, item.Path, MremoteNgAttributes.ExternalCredentialProvider));
        }
        else if (CredentialSecretValue(item) is { } encrypted)
        {
            secret = context.Options.FindSecret(encrypted);
            if (secret is null)
            {
                issues?.Add(Warning(ImportIssueKind.PasswordNotImported, item.Path, MremoteNgAttributes.Password));
            }
        }

        var hasPassword = secret is { IsEmpty: false };
        var value = new CredentialsSettings
        {
            Mode = hasPassword ? CredentialMode.Direct : CredentialMode.Prompt,
            UserName = Clean(item.Get(MremoteNgAttributes.Username)),
            Domain = Clean(item.Get(MremoteNgAttributes.Domain)),
            Password = hasPassword ? secret!.Protected : null,
        };
        return (value, value with { Password = hasPassword ? Fingerprint(secret!) : null });
    }

    private static DisplaySettings MapDisplay(MapContext context, Item item, DisplaySettings inherited, List<ImportIssue>? issues)
    {
        var resolution = Clean(item.Get(MremoteNgAttributes.Resolution));
        var sizeMode = DisplaySizeMode.FitToPane;
        ResizeMode resize;

        // The size matters only for a fixed size; otherwise it follows the inherited group (folding).
        var (width, height) = (inherited.Width, inherited.Height);
        if (Is(resolution, "SmartSize"))
        {
            resize = ResizeMode.SmartSizing;
        }
        else if (Is(resolution, "Fullscreen"))
        {
            resize = ResizeMode.Dynamic;
            issues?.Add(Warning(ImportIssueKind.FullScreenStartIgnored, item.Path));
        }
        else if (TryParseFixedResolution(resolution, out var fixedWidth, out var fixedHeight))
        {
            sizeMode = DisplaySizeMode.Fixed;
            resize = ResizeMode.None;
            width = Math.Clamp(fixedWidth, ConnectionValidator.MinResolution, ConnectionValidator.MaxResolution);
            height = Math.Clamp(fixedHeight, ConnectionValidator.MinResolution, ConnectionValidator.MaxResolution);
            if (width != fixedWidth || height != fixedHeight)
            {
                issues?.Add(Warning(ImportIssueKind.SizeAdjusted, item.Path));
            }
        }
        else
        {
            // FitToWindow, and a missing or unknown value (FitToWindow is the 1.76/1.77 default): AutomaticResize decides.
            // AutomaticResize arrived in 2.5; older files resized automatically (mRemoteNG's default).
            resize = ParseBool(item.Get(MremoteNgAttributes.AutomaticResize), fallback: context.Options.ConfVersion < 2.5m)
                ? ResizeMode.Dynamic
                : ResizeMode.None;
        }

        return new DisplaySettings
        {
            SizeMode = sizeMode,
            Width = width,
            Height = height,
            ColorDepth = MapColors(item, issues),
            ResizeMode = resize,
        };
    }

    private static ColorDepth MapColors(Item item, List<ImportIssue>? issues)
    {
        switch (Clean(item.Get(MremoteNgAttributes.Colors))?.ToUpperInvariant())
        {
            case "COLORS256" or "8":
                issues?.Add(Warning(ImportIssueKind.ColorDepthAdjusted, item.Path));
                return ColorDepth.Bpp16;
            case "COLORS15BIT" or "15":
                return ColorDepth.Bpp15;
            case "COLORS16BIT" or "16":
                return ColorDepth.Bpp16;
            case "COLORS24BIT" or "24":
                return ColorDepth.Bpp24;
            default:
                return ColorDepth.Bpp32;
        }
    }

    /// <summary><c>Res1920x1080</c> (mRemoteNG 1.76–1.77 fixed resolutions).</summary>
    private static bool TryParseFixedResolution(string? value, out int width, out int height)
    {
        width = height = 0;
        if (value is null || !value.StartsWith("Res", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var size = value.AsSpan(3);
        var separator = size.IndexOfAny('x', 'X');
        return separator > 0 &&
            int.TryParse(size[..separator], NumberStyles.None, CultureInfo.InvariantCulture, out width) &&
            int.TryParse(size[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out height);
    }

    private static ResourceSettings MapResources(MapContext context, Item item, List<ImportIssue>? issues)
    {
        var drives = DriveRedirection.None;
        switch (Clean(item.Get(MremoteNgAttributes.RedirectDiskDrives))?.ToUpperInvariant())
        {
            // Before 2.8 a bool; from 2.8 None, Local, All or Custom.
            case "TRUE" or "LOCAL" or "ALL" or "1" or "2":
                drives = DriveRedirection.All;
                break;
            case "CUSTOM" or "3":
                issues?.Add(Warning(ImportIssueKind.DriveSelectionNotSupported, item.Path));
                break;
        }

        return new ResourceSettings
        {
            // RedirectClipboard arrived in 2.7; older files shared the clipboard (mRemoteNG reads them as true).
            Clipboard = ParseBool(item.Get(MremoteNgAttributes.RedirectClipboard), fallback: context.Options.ConfVersion < 2.7m),
            Drives = drives,
            Printers = ParseBool(item.Get(MremoteNgAttributes.RedirectPrinters)),
            SmartCards = ParseBool(item.Get(MremoteNgAttributes.RedirectSmartCards)),
            Ports = ParseBool(item.Get(MremoteNgAttributes.RedirectPorts)),
            Audio = Clean(item.Get(MremoteNgAttributes.RedirectSound))?.ToUpperInvariant() switch
            {
                "LEAVEATREMOTECOMPUTER" or "1" => AudioPlayback.Remote,
                "DONOTPLAY" or "2" => AudioPlayback.None,
                _ => AudioPlayback.Local,
            },
            Microphone = ParseBool(item.Get(MremoteNgAttributes.RedirectAudioCapture)),

            // D12: true = the remote computer; false = full screen only (mstsc's default and the 1.76 behavior).
            Keyboard = ParseBool(item.Get(MremoteNgAttributes.RedirectKeys)) ? KeyboardHook.Remote : KeyboardHook.FullScreenOnly,
        };
    }

    private static ExperienceSettings MapExperience(Item item, ExperienceSettings inherited) => new()
    {
        ConnectionType = Clean(item.Get(MremoteNgAttributes.NetworkConnectionType))?.ToUpperInvariant() switch
        {
            "MODEM" or "1" => NetworkConnectionType.Modem,
            "BROADBANDLOW" or "2" => NetworkConnectionType.LowSpeedBroadband,
            "SATELLITE" or "3" => NetworkConnectionType.Satellite,
            "BROADBANDHIGH" or "4" => NetworkConnectionType.HighSpeedBroadband,
            "WAN" or "5" => NetworkConnectionType.Wan,
            "LAN" or "6" => NetworkConnectionType.Lan,
            _ => NetworkConnectionType.AutoDetect,
        },
        BitmapCaching = ParseBool(item.Get(MremoteNgAttributes.CacheBitmaps)),

        // mRemoteNG has no such settings: they follow what the node inherits (the RemoteView defaults by default).
        AutoReconnect = inherited.AutoReconnect,
        MaxReconnectAttempts = inherited.MaxReconnectAttempts,
    };

    private static SecuritySettings MapSecurity(MapContext context, Item item) => new()
    {
        ServerAuth = Clean(item.Get(MremoteNgAttributes.AuthenticationLevel))?.ToUpperInvariant() switch
        {
            "AUTHREQUIRED" or "1" => ServerAuthentication.DoNotConnect,
            "WARNONFAILEDAUTH" or "2" => ServerAuthentication.Warn,
            _ => ServerAuthentication.Connect,
        },

        // UseCredSsp arrived in 2.4; older files used mRemoteNG's default (on).
        Nla = ParseBool(item.Get(MremoteNgAttributes.UseCredSsp), fallback: context.Options.ConfVersion < 2.4m),
        AdminSession = ParseBool(item.Get(MremoteNgAttributes.ConnectToConsole)),
    };

    private static (GatewaySettings Value, GatewaySettings Compare) MapGateway(
        MapContext context,
        Item item,
        GatewaySettings inherited,
        List<ImportIssue>? issues)
    {
        if (!UsesGateway(item, out var usage, out var host))
        {
            // No gateway (the Rdp mapper ignores one without a host too): the rest does not matter (folds).
            var unused = inherited.Usage == GatewayUsage.None ? inherited : GatewaySettings.Default;
            return (unused, unused);
        }

        var kind = GatewayCredentialsKind(item);
        switch (kind)
        {
            case "YES" or "1":
                var same = new GatewaySettings { Usage = usage, Host = host, Credentials = GatewayCredentials.SameAsRemote };
                return (same, same);
            case "SMARTCARD" or "2" or "EXTERNALCREDENTIALPROVIDER" or "3" or "ACCESSTOKEN" or "4":
                issues?.Add(Warning(ImportIssueKind.GatewayCredentialsAdjusted, item.Path));
                var prompt = new GatewaySettings { Usage = usage, Host = host, Credentials = GatewayCredentials.Prompt };
                return (prompt, prompt);
        }

        // "No" (and missing or unknown: the first enum value): separate gateway credentials.
        MremoteNgSecret? secret = null;
        if (GatewaySecretValue(item) is { } encrypted)
        {
            secret = context.Options.FindSecret(encrypted);
            if (secret is null)
            {
                issues?.Add(Warning(ImportIssueKind.PasswordNotImported, item.Path, MremoteNgAttributes.GatewayPassword));
            }
        }

        var hasPassword = secret is { IsEmpty: false };
        var value = new GatewaySettings
        {
            Usage = usage,
            Host = host,
            Credentials = GatewayCredentials.Separate,
            UserName = Clean(item.Get(MremoteNgAttributes.GatewayUsername)),
            Domain = Clean(item.Get(MremoteNgAttributes.GatewayDomain)),
            Password = hasPassword ? secret!.Protected : null,
        };
        return (value, value with { Password = hasPassword ? Fingerprint(secret!) : null });
    }

    // ---- Secrets: the same rules for RequiredSecrets and Map -----------------------------------------------------

    private static bool UsesExternalCredentials(Item item) =>
        Clean(item.Get(MremoteNgAttributes.ExternalCredentialProvider)) is { } provider &&
        !string.Equals(provider, "None", StringComparison.OrdinalIgnoreCase) &&
        provider != "0";

    private static string? CredentialSecretValue(Item item) =>
        UsesExternalCredentials(item) ? null : Clean(item.Get(MremoteNgAttributes.Password));

    private static string? GatewaySecretValue(Item item)
    {
        if (!UsesGateway(item, out _, out _))
        {
            return null;
        }

        var kind = GatewayCredentialsKind(item);
        var separate = kind is not ("YES" or "1" or "SMARTCARD" or "2" or "EXTERNALCREDENTIALPROVIDER" or "3" or "ACCESSTOKEN" or "4");
        return separate ? Clean(item.Get(MremoteNgAttributes.GatewayPassword)) : null;
    }

    private static string? GatewayCredentialsKind(Item item) =>
        Clean(item.Get(MremoteNgAttributes.GatewayUseConnectionCredentials))?.ToUpperInvariant();

    private static bool UsesGateway(Item item, out GatewayUsage usage, out string? host)
    {
        usage = Clean(item.Get(MremoteNgAttributes.GatewayUsageMethod))?.ToUpperInvariant() switch
        {
            "ALWAYS" or "1" => GatewayUsage.Always,
            "DETECT" or "2" => GatewayUsage.Detect,
            _ => GatewayUsage.None,
        };
        host = Clean(item.Get(MremoteNgAttributes.GatewayHostname));
        return usage != GatewayUsage.None && host is not null;
    }

    /// <summary>A stand-in for comparing passwords by fingerprint; it is never stored.</summary>
    private static ProtectedSecret Fingerprint(MremoteNgSecret secret) => new(FingerprintScheme, secret.Fingerprint);

    // ---- Helpers --------------------------------------------------------------------------------------------------

    /// <summary>"경고만" attributes: set when a text has a value, a flag is true, the sound quality is not Dynamic, or the idle timeout is above 0.</summary>
    private static bool IsUnsupportedOptionSet(string attribute, string? value) => attribute switch
    {
        MremoteNgAttributes.UseRestrictedAdmin or MremoteNgAttributes.UseRcg => ParseBool(value),
        MremoteNgAttributes.SoundQuality => Clean(value)?.ToUpperInvariant() is "MEDIUM" or "HIGH" or "1" or "2",
        MremoteNgAttributes.MinutesToIdleTimeout =>
            int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes) && minutes > 0,
        _ => Clean(value) is not null,
    };

    /// <summary>mRemoteNG's bool reading: "true"/"True"/"false" …; missing or anything else is <paramref name="fallback"/>.</summary>
    private static bool ParseBool(string? value, bool fallback = false) => bool.TryParse(value?.Trim(), out var result) ? result : fallback;

    private static bool Is(string? value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Join(string parentPath, string name) => parentPath.Length == 0 ? name : parentPath + PathSeparator + name;

    private static ImportIssue Warning(ImportIssueKind kind, string path, string? detail = null) =>
        new(ImportIssueSeverity.Warning, kind, path, detail);

    /// <summary>One mRemoteNG node with its effective attribute values (inheritance resolved).</summary>
    private sealed class Item(MremoteNgNode source, string?[] values, bool[] inherited)
    {
        public MremoteNgNode Source { get; } = source;

        /// <summary>Effective values by attribute index (null = missing).</summary>
        public string?[] Values { get; } = values;

        public List<Item> Children { get; } = [];

        public string Name { get; set; } = string.Empty;

        public string Path { get; set; } = string.Empty;

        /// <summary>An imported connection, or a folder with at least one imported connection below it.</summary>
        public bool Emit { get; set; }

        public ImportIssueKind? SkipKind { get; set; }

        public string? SkipDetail { get; set; }

        public string? Host { get; set; }

        public int Port { get; set; } = ConnectionNode.DefaultPort;

        public bool PortReset { get; set; }

        public string? Get(string attribute) => Values[AttributeIndex[attribute]];

        /// <summary>True when the value came from the parent container (inheritance active and the flag set).</summary>
        public bool IsInherited(string attribute) => inherited[AttributeIndex[attribute]];
    }

    private sealed class MapContext(MremoteNgMapOptions options)
    {
        public MremoteNgMapOptions Options { get; } = options;

        public List<Node> Nodes { get; } = [];

        public List<ImportIssue> Issues { get; } = [];

        public int SecretsImported { get; set; }
    }
}
