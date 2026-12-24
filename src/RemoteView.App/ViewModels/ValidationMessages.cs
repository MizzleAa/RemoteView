using System.Globalization;
using RemoteView.App.Resources;
using RemoteView.Core.Services;

namespace RemoteView.App.ViewModels;

/// <summary>Turns Core's <see cref="ValidationError"/> (field + kind + range) into UI text from Strings.resx.</summary>
public static class ValidationMessages
{
    public static string For(ValidationError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return (error.Field, error.Kind) switch
        {
            (ValidationFields.Name, ValidationErrorKind.Required) => Strings.Validation_NameRequired,
            (ValidationFields.Host, ValidationErrorKind.Required) => Strings.Validation_HostRequired,
            (ValidationFields.Host, ValidationErrorKind.Invalid) => Strings.Validation_HostInvalid,
            (ValidationFields.Port, ValidationErrorKind.OutOfRange) => Range(Strings.Validation_PortRange, error),
            (ValidationFields.DisplayWidth or ValidationFields.DisplayHeight, ValidationErrorKind.OutOfRange) =>
                Range(Strings.Validation_ResolutionRange, error),
            (ValidationFields.CredentialsProfile, ValidationErrorKind.Required) => Strings.Validation_ProfileRequired,
            (ValidationFields.GoogleRemoteDeviceUrl, ValidationErrorKind.Invalid) => Strings.Validation_DeviceLink,
            (_, ValidationErrorKind.Required) => Strings.Validation_Required,
            (_, ValidationErrorKind.OutOfRange) => Range(Strings.Validation_Range, error),
            _ => Strings.Validation_Invalid,
        };
    }

    private static string Range(string format, ValidationError error) =>
        string.Format(CultureInfo.CurrentCulture, format, error.Min, error.Max);
}
