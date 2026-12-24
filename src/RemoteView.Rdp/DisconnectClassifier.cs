using RemoteView.Core.Sessions;

namespace RemoteView.Rdp;

/// <summary>
/// Turns ActiveX disconnect codes into <see cref="DisconnectInfo"/> (pure). Reason codes are those of
/// IMsTscAxEvents::OnDisconnected, extended codes those of ExtendedDisconnectReasonCode (Microsoft Learn and
/// docs/rdp/mstscax-api.md, checked 2026-12-18).
/// </summary>
internal static class DisconnectClassifier
{
    /// <summary>disconnectReasonLocalNotError: this app (or the local user) disconnected. Not an error.</summary>
    public const int ReasonLocal = 1;

    /// <summary>disconnectReasonRemoteByUser: the user disconnected on the remote side. Not an error.</summary>
    public const int ReasonRemoteByUser = 2;

    /// <summary>disconnectReasonByServer: the server ended the connection. Not an error.</summary>
    public const int ReasonByServer = 3;

    /// <summary>DNS lookup, socket, time-out and invalid-address failures.</summary>
    private static readonly HashSet<int> NetworkReasons = [260, 264, 516, 520, 772, 776, 1028, 1288, 1540, 1796, 2052, 2308];

    /// <summary>SSL_ERR_* codes: logon failure, account and password problems, smart card, certificate, delegation.</summary>
    private static readonly HashSet<int> AuthenticationReasons =
        [2055, 2567, 2823, 3079, 3335, 3591, 3847, 4615, 5639, 5895, 6151, 6919, 7175, 8455, 8711];

    /// <summary>License negotiation failed / licensing time-out.</summary>
    private static readonly HashSet<int> ServerReasons = [2056, 2312];

    /// <summary>discReason 1, 2 and 3 are normal endings, not errors (IMsTscAxEvents::OnDisconnected).</summary>
    public static bool IsNormal(int reason) => reason is ReasonLocal or ReasonRemoteByUser or ReasonByServer;

    public static DisconnectKind Classify(int reason, int extendedReason)
    {
        switch (reason)
        {
            case ReasonLocal:
                return DisconnectKind.LocalUser;
            case ReasonRemoteByUser:
                return DisconnectKind.RemoteUser;
            case ReasonByServer:
                // exDiscReasonRpcInitiatedDisconnectByUser (11), exDiscReasonLogoffByUser (12)
                return extendedReason is 11 or 12 ? DisconnectKind.RemoteUser : DisconnectKind.Server;
        }

        DisconnectKind? byExtended = extendedReason switch
        {
            11 or 12 => DisconnectKind.RemoteUser,

            // ServerInsufficientPrivileges, ServerFreshCredsRequired, RdpEncInvalidCredentials
            9 or 10 or 768 => DisconnectKind.Authentication,

            // API disconnect/logoff, idle and logon time-outs, replaced by another connection, out of memory, denied,
            // denied for FIPS, shutdown, reboot, session locked (Entra ID), licensing (256..267)
            (>= 1 and <= 8) or 25 or 26 or 28 or (>= 256 and <= 267) => DisconnectKind.Server,
            _ => null,
        };
        if (byExtended is { } kind)
        {
            return kind;
        }

        if (NetworkReasons.Contains(reason))
        {
            return DisconnectKind.Network;
        }

        // Every documented SSL_ERR_* reason ends in 0x07 (0x807 … 0x2207); newer ones are expected to follow suit.
        if (AuthenticationReasons.Contains(reason) || (reason > 0xFF && (reason & 0xFF) == 0x07))
        {
            return DisconnectKind.Authentication;
        }

        return ServerReasons.Contains(reason) ? DisconnectKind.Server : DisconnectKind.Unknown;
    }

    /// <summary>
    /// Builds the info for OnDisconnected. <paramref name="description"/> is <c>GetErrorDescription(reason, extended)</c>.
    /// For normal endings Windows often has no specific text and returns its generic message (the same as
    /// <c>GetErrorDescription(0, 0)</c>, "내부 오류가 발생했습니다." on a Korean system): that text is misleading, so
    /// the description is left empty and the caller describes the ending from <see cref="DisconnectInfo.Kind"/>.
    /// The description can also be empty for some errors (2055 and 6151 return an empty string).
    /// </summary>
    public static DisconnectInfo Create(int reason, int extendedReason, string? description, string? genericDescription)
    {
        var text = description?.Trim() ?? string.Empty;
        if (IsNormal(reason)
            && genericDescription is not null
            && string.Equals(text, genericDescription.Trim(), StringComparison.Ordinal))
        {
            text = string.Empty;
        }

        return new DisconnectInfo(reason, extendedReason, Classify(reason, extendedReason), text);
    }

    /// <summary>OnFatalError: <see cref="DisconnectInfo.Reason"/> carries the fatal error code (0–7, 100).</summary>
    public static DisconnectInfo FromFatalError(int errorCode) => new(errorCode, 0, DisconnectKind.Fatal, string.Empty);

    /// <summary>The ActiveX could not be created or the connection could not be started locally.</summary>
    public static DisconnectInfo FromLocalFailure(DisconnectKind kind) => new(0, 0, kind, string.Empty);
}
