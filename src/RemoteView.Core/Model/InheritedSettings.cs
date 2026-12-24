namespace RemoteView.Core.Model;

/// <summary>
/// What a node placed directly inside a folder (or at the top level) inherits: every group filled in from the folder
/// chain and the defaults, plus where each group came from (<see cref="SettingOrigin.Folder"/> or
/// <see cref="SettingOrigin.Defaults"/>). Profiles are not expanded: a <see cref="CredentialMode.Profile"/> group is
/// returned as stored (the editors show it, imports compare against it).
/// </summary>
/// <param name="Values">The inherited value of every group.</param>
/// <param name="Origins">The origin of every group.</param>
public sealed record InheritedSettings(SettingsSet Values, IReadOnlyDictionary<SettingsGroup, SettingOrigin> Origins);
