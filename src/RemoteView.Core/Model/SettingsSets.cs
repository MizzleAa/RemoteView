namespace RemoteView.Core.Model;

/// <summary>
/// Per-node overrides. A null group means "inherit the whole group from the parent folder, then the defaults".
/// </summary>
public sealed record SettingsOverrides
{
    /// <summary>No overrides: every group is inherited.</summary>
    public static SettingsOverrides Empty { get; } = new();

    public CredentialsSettings? Credentials { get; init; }

    public DisplaySettings? Display { get; init; }

    public ResourceSettings? Resources { get; init; }

    public ExperienceSettings? Experience { get; init; }

    public SecuritySettings? Security { get; init; }

    public GatewaySettings? Gateway { get; init; }

    /// <summary>True when no group is overridden.</summary>
    public bool IsEmpty =>
        Credentials is null && Display is null && Resources is null &&
        Experience is null && Security is null && Gateway is null;
}

/// <summary>
/// A complete set of settings (every group is non-null). Used for the global defaults.
/// </summary>
public sealed record SettingsSet
{
    /// <summary>Values equal to mstsc's default behavior.</summary>
    public static SettingsSet Default { get; } = new();

    public CredentialsSettings Credentials { get; init; } = CredentialsSettings.Default;

    public DisplaySettings Display { get; init; } = DisplaySettings.Default;

    public ResourceSettings Resources { get; init; } = ResourceSettings.Default;

    public ExperienceSettings Experience { get; init; } = ExperienceSettings.Default;

    public SecuritySettings Security { get; init; } = SecuritySettings.Default;

    public GatewaySettings Gateway { get; init; } = GatewaySettings.Default;
}
