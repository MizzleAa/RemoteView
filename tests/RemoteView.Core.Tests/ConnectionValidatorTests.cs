using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

public sealed class ConnectionValidatorTests
{
    [Fact]
    public void Validate_ValidConnection_ReturnsNoErrors()
    {
        Assert.Empty(ConnectionValidator.Validate(TestData.Connection()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_BlankName_ReturnsRequired(string name)
    {
        var errors = ConnectionValidator.Validate(TestData.Connection(name));

        var error = Assert.Single(errors);
        Assert.Equal(new ValidationError(ValidationFields.Name, ValidationErrorKind.Required), error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Validate_BlankHost_ReturnsRequired(string host)
    {
        var errors = ConnectionValidator.Validate(TestData.Connection(host: host));

        Assert.Equal([new ValidationError(ValidationFields.Host, ValidationErrorKind.Required)], errors);
    }

    [Theory]
    [InlineData("web 01")]
    [InlineData("web-01:3390")]
    [InlineData("[::1]")]
    [InlineData("user@web-01")]
    public void Validate_MalformedHost_ReturnsInvalid(string host)
    {
        var errors = ConnectionValidator.Validate(TestData.Connection(host: host));

        Assert.Equal([new ValidationError(ValidationFields.Host, ValidationErrorKind.Invalid)], errors);
    }

    [Theory]
    [InlineData(" web-01 ")]
    [InlineData("192.0.2.1")]
    [InlineData("2001:db8::1")]
    [InlineData("서버-01")]
    public void Validate_AcceptableHost_ReturnsNoErrors(string host)
    {
        Assert.Empty(ConnectionValidator.Validate(TestData.Connection(host: host)));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(3389, true)]
    [InlineData(65535, true)]
    [InlineData(65536, false)]
    [InlineData(-1, false)]
    public void Validate_PortBoundaries(int port, bool valid)
    {
        var errors = ConnectionValidator.Validate(TestData.Connection() with { Port = port });

        if (valid)
        {
            Assert.Empty(errors);
        }
        else
        {
            Assert.Equal([new ValidationError(ValidationFields.Port, ValidationErrorKind.OutOfRange, 1, 65535)], errors);
        }
    }

    [Theory]
    [InlineData(199, false)]
    [InlineData(200, true)]
    [InlineData(8192, true)]
    [InlineData(8193, false)]
    public void Validate_FixedWidthBoundaries(int width, bool valid)
    {
        var display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = width, Height = 1080 };
        var errors = ConnectionValidator.Validate(WithDisplay(display));

        ValidationError[] expected = valid ? [] : [new ValidationError(ValidationFields.DisplayWidth, ValidationErrorKind.OutOfRange, 200, 8192)];
        Assert.Equal(expected, errors);
    }

    [Theory]
    [InlineData(199, false)]
    [InlineData(200, true)]
    [InlineData(8192, true)]
    [InlineData(8193, false)]
    public void Validate_FixedHeightBoundaries(int height, bool valid)
    {
        var display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1920, Height = height };
        var errors = ConnectionValidator.Validate(WithDisplay(display));

        ValidationError[] expected = valid ? [] : [new ValidationError(ValidationFields.DisplayHeight, ValidationErrorKind.OutOfRange, 200, 8192)];
        Assert.Equal(expected, errors);
    }

    [Fact]
    public void Validate_FitToPane_IgnoresWidthAndHeight()
    {
        var display = new DisplaySettings { SizeMode = DisplaySizeMode.FitToPane, Width = 1, Height = 99999 };

        Assert.Empty(ConnectionValidator.Validate(WithDisplay(display)));
    }

    [Fact]
    public void Validate_SeveralProblems_ReturnsOneErrorPerField()
    {
        var display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 100, Height = 9000 };
        var connection = new ConnectionNode
        {
            Id = Guid.NewGuid(),
            Name = " ",
            Host = "",
            Port = 0,
            Settings = new SettingsOverrides { Display = display },
        };

        var fields = ConnectionValidator.Validate(connection).Select(e => e.Field);

        Assert.Equal([ValidationFields.Name, ValidationFields.Host, ValidationFields.Port, ValidationFields.DisplayWidth, ValidationFields.DisplayHeight], fields);
    }

    [Fact]
    public void Validate_FolderWithBlankName_ReturnsRequired()
    {
        var errors = ConnectionValidator.Validate(TestData.Folder(" "));

        Assert.Equal([new ValidationError(ValidationFields.Name, ValidationErrorKind.Required)], errors);
    }

    [Fact]
    public void Validate_FolderWithInvalidFixedDisplay_ReturnsDisplayErrors()
    {
        var display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 8193, Height = 600 };
        var folder = TestData.Folder("ops", settings: new SettingsOverrides { Display = display });

        Assert.Equal([new ValidationError(ValidationFields.DisplayWidth, ValidationErrorKind.OutOfRange, 200, 8192)], ConnectionValidator.Validate(folder));
    }

    [Fact]
    public void ValidateDisplay_NullOrDefault_ReturnsNoErrors()
    {
        Assert.Empty(ConnectionValidator.ValidateDisplay(null));
        Assert.Empty(ConnectionValidator.ValidateDisplay(DisplaySettings.Default));
    }

    public static TheoryData<Guid?> MissingProfileIds => new() { (Guid?)null, Guid.Empty };

    [Theory]
    [MemberData(nameof(MissingProfileIds))]
    public void Validate_ProfileModeWithoutProfile_ReturnsRequired(Guid? profileId)
    {
        var credentials = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = profileId } };
        var expected = new ValidationError(ValidationFields.CredentialsProfile, ValidationErrorKind.Required);

        Assert.Equal([expected], ConnectionValidator.Validate(TestData.Connection() with { Settings = credentials }));
        Assert.Equal([expected], ConnectionValidator.Validate(TestData.Folder("ops", settings: credentials)));
    }

    [Theory]
    [InlineData(CredentialMode.Direct)]
    [InlineData(CredentialMode.Prompt)]
    [InlineData(CredentialMode.Profile)]
    public void Validate_CredentialModesWithWhatTheyNeed_AreValid(CredentialMode mode)
    {
        // Whether the profile exists is the catalog's job; the validator only needs an id.
        var credentials = new CredentialsSettings { Mode = mode, ProfileId = mode == CredentialMode.Profile ? Guid.NewGuid() : null };

        Assert.Empty(ConnectionValidator.Validate(TestData.Connection() with { Settings = new SettingsOverrides { Credentials = credentials } }));
    }

    // ---- Google Remote (GR-01) --------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, null, ValidationFields.GoogleRemote, ValidationErrorKind.Required)]
    [InlineData(true, "https://evil.example.test/access/session/x", ValidationFields.GoogleRemoteDeviceUrl, ValidationErrorKind.Invalid)]
    [InlineData(true, "http://remotedesktop.google.com/access/session/x", ValidationFields.GoogleRemoteDeviceUrl, ValidationErrorKind.Invalid)]
    [InlineData(true, "https://remotedesktop.google.com/support", ValidationFields.GoogleRemoteDeviceUrl, ValidationErrorKind.Invalid)]
    [InlineData(true, GoogleRemoteLink.AccessUrl, ValidationFields.GoogleRemoteDeviceUrl, ValidationErrorKind.Invalid)]
    [InlineData(true, "javascript:alert(1)", ValidationFields.GoogleRemoteDeviceUrl, ValidationErrorKind.Invalid)]
    [InlineData(true, "Dummy-Device-01", ValidationFields.GoogleRemoteDeviceUrl, ValidationErrorKind.Invalid)]
    [InlineData(true, "https://remotedesktop.google.com/access/session/Dummy​-Device-01", ValidationFields.GoogleRemoteDeviceUrl, ValidationErrorKind.Invalid)]
    [InlineData(true, "https://remote‮desktop.google.com/access/session/Dummy-Device-01", ValidationFields.GoogleRemoteDeviceUrl, ValidationErrorKind.Invalid)]
    [InlineData(true, "​", ValidationFields.GoogleRemoteDeviceUrl, ValidationErrorKind.Invalid)]
    public void GoogleRemote_MissingSettingsOrBadLink_IsInvalid(bool hasSettings, string? deviceUrl, string field, ValidationErrorKind kind)
    {
        var settings = hasSettings ? new GoogleRemoteSettings { DeviceUrl = deviceUrl } : null;

        Assert.Equal([new ValidationError(field, kind)], ConnectionValidator.Validate(GoogleRemote(settings)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://remotedesktop.google.com/access/session/Dummy-Device-01")]
    [InlineData(" <https://remotedesktop.google.com/access/session/Dummy-Device-01/?code=x> ")]
    [InlineData("​﻿<⁦https://remotedesktop.google.com/access/session/Dummy-Device-01⁩>‎ ")]
    public void GoogleRemote_NoLinkOrADeviceLink_IsValid(string? deviceUrl)
    {
        Assert.Empty(ConnectionValidator.Validate(GoogleRemote(new GoogleRemoteSettings { DeviceUrl = deviceUrl })));
    }

    [Fact]
    public void GoogleRemote_HostPortAndRdpGroups_AreNotChecked()
    {
        var node = GoogleRemote(new GoogleRemoteSettings()) with
        {
            Host = "not a host",
            Port = 0,
            Settings = new SettingsOverrides
            {
                Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1, Height = 1 },
                Credentials = new CredentialsSettings { Mode = CredentialMode.Profile },
            },
        };

        Assert.Empty(ConnectionValidator.Validate(node));
    }

    [Fact]
    public void GoogleRemote_BlankName_IsRequired()
    {
        Assert.Equal(
            [new ValidationError(ValidationFields.Name, ValidationErrorKind.Required), new ValidationError(ValidationFields.GoogleRemote, ValidationErrorKind.Required)],
            ConnectionValidator.Validate(GoogleRemote(null) with { Name = " " }));
    }

    [Fact]
    public void Rdp_HostIsStillRequired_EvenWithGoogleRemoteSettings()
    {
        var node = TestData.Connection(host: string.Empty) with { GoogleRemote = new GoogleRemoteSettings() };

        Assert.Equal([new ValidationError(ValidationFields.Host, ValidationErrorKind.Required)], ConnectionValidator.Validate(node));
    }

    private static ConnectionNode GoogleRemote(GoogleRemoteSettings? settings) => new()
    {
        Id = Guid.NewGuid(),
        Name = "집 PC",
        Host = string.Empty,
        Protocol = ConnectionProtocol.GoogleRemote,
        GoogleRemote = settings,
    };

    private static ConnectionNode WithDisplay(DisplaySettings display) =>
        TestData.Connection() with { Settings = new SettingsOverrides { Display = display } };
}
