using RemoteView.Core.Model;

namespace RemoteView.Core.Services;

public enum ValidationErrorKind
{
    /// <summary>The value is missing or blank.</summary>
    Required,

    /// <summary>The number is outside <see cref="ValidationError.Min"/>..<see cref="ValidationError.Max"/>.</summary>
    OutOfRange,

    /// <summary>The value has an invalid format.</summary>
    Invalid,
}

/// <summary>One field error. UI text comes from App resources keyed by <see cref="Field"/> and <see cref="Kind"/>.</summary>
public sealed record ValidationError(string Field, ValidationErrorKind Kind, int? Min = null, int? Max = null);

/// <summary>Field keys used in <see cref="ValidationError.Field"/>.</summary>
public static class ValidationFields
{
    public const string Name = "Name";
    public const string Host = "Host";
    public const string Port = "Port";
    public const string DisplayWidth = "Display.Width";
    public const string DisplayHeight = "Display.Height";

    /// <summary>The credentials group uses <see cref="CredentialMode.Profile"/> without a profile.</summary>
    public const string CredentialsProfile = "Credentials.Profile";

    /// <summary>A Google Remote connection has no <see cref="ConnectionNode.GoogleRemote"/> settings.</summary>
    public const string GoogleRemote = "GoogleRemote";

    /// <summary>The Google Remote device link is not a device link (<see cref="GoogleRemoteLink.TryNormalizeDeviceUrl"/>).</summary>
    public const string GoogleRemoteDeviceUrl = "GoogleRemote.DeviceUrl";
}

/// <summary>
/// Validates nodes before they are saved. RDP connections: name and host required, port 1–65535,
/// fixed resolution 200–8192 (only when the display group is overridden with SizeMode = Fixed),
/// and a profile when the credentials group is overridden with Mode = Profile.
/// Whether that profile exists is checked by <c>ConnectionCatalog</c> (the validator has no catalog).
/// Google Remote connections (GR-01): name required, <see cref="ConnectionNode.GoogleRemote"/> required, and a device
/// link, when there is one (not blank), must be a device link. Their host, port and RDP settings are not checked (the
/// catalog clears them).
/// </summary>
public static class ConnectionValidator
{
    public const int MinPort = HostAddressParser.MinPort;
    public const int MaxPort = HostAddressParser.MaxPort;
    public const int MinResolution = 200;
    public const int MaxResolution = 8192;

    /// <summary>Returns every field error (empty when valid). Leading/trailing spaces are ignored.</summary>
    public static IReadOnlyList<ValidationError> Validate(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var errors = new List<ValidationError>();
        if (string.IsNullOrWhiteSpace(node.Name))
        {
            errors.Add(new ValidationError(ValidationFields.Name, ValidationErrorKind.Required));
        }

        switch (node)
        {
            case ConnectionNode { Protocol: ConnectionProtocol.GoogleRemote } google:
                AddGoogleRemoteErrors(google.GoogleRemote, errors);
                break;

            case ConnectionNode connection:
                if (string.IsNullOrWhiteSpace(connection.Host))
                {
                    errors.Add(new ValidationError(ValidationFields.Host, ValidationErrorKind.Required));
                }
                else if (!HostAddressParser.IsValidHost(connection.Host.Trim()))
                {
                    errors.Add(new ValidationError(ValidationFields.Host, ValidationErrorKind.Invalid));
                }

                if (!HostAddressParser.IsValidPort(connection.Port))
                {
                    errors.Add(new ValidationError(ValidationFields.Port, ValidationErrorKind.OutOfRange, MinPort, MaxPort));
                }

                AddCredentialsErrors(connection.Settings?.Credentials, errors);
                AddDisplayErrors(connection.Settings?.Display, errors);
                break;

            case FolderNode folder:
                AddCredentialsErrors(folder.Settings?.Credentials, errors);
                AddDisplayErrors(folder.Settings?.Display, errors);
                break;
        }

        return errors;
    }

    /// <summary>Validates a display group (for example the global defaults). Width/height matter only when Fixed.</summary>
    public static IReadOnlyList<ValidationError> ValidateDisplay(DisplaySettings? display)
    {
        var errors = new List<ValidationError>();
        AddDisplayErrors(display, errors);
        return errors;
    }

    private static void AddGoogleRemoteErrors(GoogleRemoteSettings? settings, List<ValidationError> errors)
    {
        if (settings is null)
        {
            errors.Add(new ValidationError(ValidationFields.GoogleRemote, ValidationErrorKind.Required));
        }
        else if (!string.IsNullOrWhiteSpace(settings.DeviceUrl) && !GoogleRemoteLink.TryNormalizeDeviceUrl(settings.DeviceUrl, out _))
        {
            errors.Add(new ValidationError(ValidationFields.GoogleRemoteDeviceUrl, ValidationErrorKind.Invalid));
        }
    }

    private static void AddCredentialsErrors(CredentialsSettings? credentials, List<ValidationError> errors)
    {
        if (credentials is { Mode: CredentialMode.Profile } && (credentials.ProfileId is null || credentials.ProfileId == Guid.Empty))
        {
            errors.Add(new ValidationError(ValidationFields.CredentialsProfile, ValidationErrorKind.Required));
        }
    }

    private static void AddDisplayErrors(DisplaySettings? display, List<ValidationError> errors)
    {
        if (display is null || display.SizeMode != DisplaySizeMode.Fixed)
        {
            return;
        }

        if (display.Width is < MinResolution or > MaxResolution)
        {
            errors.Add(new ValidationError(ValidationFields.DisplayWidth, ValidationErrorKind.OutOfRange, MinResolution, MaxResolution));
        }

        if (display.Height is < MinResolution or > MaxResolution)
        {
            errors.Add(new ValidationError(ValidationFields.DisplayHeight, ValidationErrorKind.OutOfRange, MinResolution, MaxResolution));
        }
    }
}
