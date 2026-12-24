using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RemoteView.App.Resources;
using RemoteView.Core.Model;
using ColorDepth = RemoteView.Core.Model.ColorDepth;
using ResizeMode = RemoteView.Core.Model.ResizeMode;

namespace RemoteView.App.ViewModels.Modals.Editor;

/// <summary>A choice for a ComboBox: the value and its label.</summary>
public sealed record Option<T>(T Value, string Label);

/// <summary>Display group (RD-02): size mode, fixed size, color depth, resize behavior.</summary>
public sealed partial class DisplaySectionViewModel : InheritableSectionViewModel<DisplaySettings>
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFixed))]
    private DisplaySizeMode _sizeMode;

    [ObservableProperty]
    private string _widthText = string.Empty;

    [ObservableProperty]
    private string _heightText = string.Empty;

    [ObservableProperty]
    private ColorDepth _colorDepth;

    [ObservableProperty]
    private ResizeMode _resizeMode;

    public DisplaySectionViewModel()
        : base(DisplaySettings.Default)
    {
        Apply(DisplaySettings.Default);
    }

    public bool IsFixed => SizeMode == DisplaySizeMode.Fixed;

    public IReadOnlyList<Option<ColorDepth>> ColorDepths { get; } =
    [
        new(ColorDepth.Bpp32, Strings.ColorDepth_32),
        new(ColorDepth.Bpp24, Strings.ColorDepth_24),
        new(ColorDepth.Bpp16, Strings.ColorDepth_16),
        new(ColorDepth.Bpp15, Strings.ColorDepth_15),
    ];

    /// <summary>Parses the fixed size. False when a field is not a number (range checks are Core's job).</summary>
    public bool TryGetSize(out int width, out int height)
    {
        var widthOk = TryParse(WidthText, out width);
        var heightOk = TryParse(HeightText, out height);
        return widthOk && heightOk;
    }

    internal static bool TryParse(string text, out int value) =>
        int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value);

    protected override void Apply(DisplaySettings value)
    {
        SizeMode = value.SizeMode;
        WidthText = value.Width.ToString(CultureInfo.InvariantCulture);
        HeightText = value.Height.ToString(CultureInfo.InvariantCulture);
        ColorDepth = value.ColorDepth;
        ResizeMode = value.ResizeMode;
        ReportError(nameof(WidthText), null);
        ReportError(nameof(HeightText), null);
    }

    protected override DisplaySettings Create()
    {
        // Unparsable sizes keep the inherited value; the editor blocks saving before that matters.
        var width = TryParse(WidthText, out var w) ? w : Inherited.Width;
        var height = TryParse(HeightText, out var h) ? h : Inherited.Height;
        return new DisplaySettings
        {
            SizeMode = SizeMode,
            Width = width,
            Height = height,
            ColorDepth = ColorDepth,
            ResizeMode = ResizeMode,
        };
    }
}

/// <summary>Local resources group (RD-01, RD-03, SS-10): redirections, audio and the Windows key combinations.</summary>
public sealed partial class ResourcesSectionViewModel : InheritableSectionViewModel<ResourceSettings>
{
    [ObservableProperty]
    private bool _clipboard;

    [ObservableProperty]
    private bool _allDrives;

    [ObservableProperty]
    private bool _printers;

    [ObservableProperty]
    private bool _smartCards;

    [ObservableProperty]
    private bool _ports;

    [ObservableProperty]
    private AudioPlayback _audio;

    [ObservableProperty]
    private bool _microphone;

    [ObservableProperty]
    private KeyboardHook _keyboard;

    public ResourcesSectionViewModel()
        : base(ResourceSettings.Default)
    {
        Apply(ResourceSettings.Default);
    }

    protected override void Apply(ResourceSettings value)
    {
        Clipboard = value.Clipboard;
        AllDrives = value.Drives == DriveRedirection.All;
        Printers = value.Printers;
        SmartCards = value.SmartCards;
        Ports = value.Ports;
        Audio = value.Audio;
        Microphone = value.Microphone;
        Keyboard = value.Keyboard;
    }

    protected override ResourceSettings Create() => new()
    {
        Clipboard = Clipboard,
        Drives = AllDrives ? DriveRedirection.All : DriveRedirection.None,
        Printers = Printers,
        SmartCards = SmartCards,
        Ports = Ports,
        Audio = Audio,
        Microphone = Microphone,
        Keyboard = Keyboard,
    };
}

/// <summary>Security group (RD-05, RD-08): server authentication, NLA, admin session.</summary>
public sealed partial class SecuritySectionViewModel : InheritableSectionViewModel<SecuritySettings>
{
    [ObservableProperty]
    private ServerAuthentication _serverAuth;

    [ObservableProperty]
    private bool _nla;

    [ObservableProperty]
    private bool _adminSession;

    public SecuritySectionViewModel()
        : base(SecuritySettings.Default)
    {
        Apply(SecuritySettings.Default);
    }

    protected override void Apply(SecuritySettings value)
    {
        ServerAuth = value.ServerAuth;
        Nla = value.Nla;
        AdminSession = value.AdminSession;
    }

    protected override SecuritySettings Create() => new()
    {
        ServerAuth = ServerAuth,
        Nla = Nla,
        AdminSession = AdminSession,
    };
}
