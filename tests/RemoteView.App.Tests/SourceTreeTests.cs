using System.Globalization;
using System.IO;
using System.Xml.Linq;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.ViewModels;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Infrastructure;

namespace RemoteView.App.Tests;

/// <summary>Finds files of the source tree (the folder that holds RemoteView.slnx) from the test output folder.</summary>
internal static class SourceTree
{
    private static readonly Lazy<string> Root = new(() =>
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "RemoteView.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("RemoteView.slnx was not found above " + AppContext.BaseDirectory);
    });

    public static XDocument Xaml(params string[] relativePath) => XDocument.Load(Path.Combine([Root.Value, .. relativePath]));

    public static string[] Lines(params string[] relativePath) => File.ReadAllLines(Path.Combine([Root.Value, .. relativePath]));

    /// <summary>Source files under <paramref name="relativeDirectory"/> (build output folders excluded).</summary>
    public static IEnumerable<string> Files(string relativeDirectory, string pattern) =>
        Directory.EnumerateFiles(Path.Combine(Root.Value, relativeDirectory), pattern, SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"));

    public static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
}

/// <summary>
/// SH-04 ("라이트/다크 모두 대비 기준을 충족한다") and NFR-07 (WCAG AA): in both themes the text colors reach 4.5:1 on every
/// surface they are drawn on, status dots and other non-text indicators 3:1 (WCAG 1.4.11), and the text on a danger
/// button 4.5:1. Reads the color tokens from Themes/Tokens.Light.xaml and Tokens.Dark.xaml.
/// </summary>
public sealed class DesignTokenContrastTests
{
    private static readonly string[] Surfaces = ["RV.Color.Background", "RV.Color.Surface", "RV.Color.SurfaceSubtle"];

    private static readonly string[] Texts = ["RV.Color.TextPrimary", "RV.Color.TextSecondary"];

    private static readonly string[] Indicators =
    [
        "RV.Color.Status.Connected", "RV.Color.Status.Connecting", "RV.Color.Status.Error", "RV.Color.Status.Idle", "RV.Color.Danger",
    ];

    public static TheoryData<string> Themes => new() { "Light", "Dark" };

    [Theory]
    [MemberData(nameof(Themes))]
    public void Text_OnEverySurface_ReachesFourAndAHalfToOne(string theme)
    {
        var colors = Tokens(theme);

        foreach (var surface in Surfaces)
        {
            foreach (var text in Texts)
            {
                var ratio = Contrast(colors[text], colors[surface]);
                Assert.True(ratio >= 4.5, $"{theme}: {text} on {surface} is {ratio:F2}:1 (WCAG AA text needs 4.5:1).");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void StatusColors_OnEverySurface_ReachThreeToOne(string theme)
    {
        var colors = Tokens(theme);

        foreach (var surface in Surfaces)
        {
            foreach (var indicator in Indicators)
            {
                var ratio = Contrast(colors[indicator], colors[surface]);
                Assert.True(ratio >= 3.0, $"{theme}: {indicator} on {surface} is {ratio:F2}:1 (WCAG 1.4.11 needs 3:1).");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void TextOnDanger_ReachesFourAndAHalfToOne(string theme)
    {
        var colors = Tokens(theme);

        var ratio = Contrast(colors["RV.Color.TextOnDanger"], colors["RV.Color.Danger"]);

        Assert.True(ratio >= 4.5, $"{theme}: TextOnDanger on Danger is {ratio:F2}:1.");
    }

    [Fact]
    public void BothThemes_DefineTheSameOpaqueTextAndSurfaceTokens()
    {
        var light = Tokens("Light");
        var dark = Tokens("Dark");

        Assert.Equal(light.Keys.Order(StringComparer.Ordinal), dark.Keys.Order(StringComparer.Ordinal));
        foreach (var key in Surfaces.Concat(Texts).Concat(Indicators))
        {
            Assert.Equal(0xFF, light[key].A);
            Assert.Equal(0xFF, dark[key].A);
        }
    }

    /// <summary>The SolidColorBrush tokens with a literal color (the accent follows the system and is skipped).</summary>
    private static Dictionary<string, (byte A, byte R, byte G, byte B)> Tokens(string theme)
    {
        var document = SourceTree.Xaml("src", "RemoteView.App", "Themes", $"Tokens.{theme}.xaml");
        var tokens = new Dictionary<string, (byte, byte, byte, byte)>(StringComparer.Ordinal);
        foreach (var brush in document.Descendants(SourceTree.Presentation + "SolidColorBrush"))
        {
            var key = (string?)brush.Attribute(SourceTree.X + "Key");
            var color = (string?)brush.Attribute("Color");
            if (key is not null && color is not null && color.StartsWith('#'))
            {
                tokens[key] = Parse(color);
            }
        }

        return tokens;
    }

    private static (byte A, byte R, byte G, byte B) Parse(string hex)
    {
        var digits = hex[1..];
        var value = uint.Parse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var alpha = digits.Length == 6 ? (byte)0xFF : (byte)(value >> 24);
        return (alpha, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    /// <summary>WCAG 2.x contrast ratio of two opaque colors.</summary>
    private static double Contrast((byte A, byte R, byte G, byte B) a, (byte A, byte R, byte G, byte B) b)
    {
        var (light, dark) = (Luminance(a), Luminance(b));
        if (light < dark)
        {
            (light, dark) = (dark, light);
        }

        return (light + 0.05) / (dark + 0.05);
    }

    private static double Luminance((byte A, byte R, byte G, byte B) color) =>
        (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));

    private static double Channel(byte value)
    {
        var c = value / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}

/// <summary>
/// The status dot (SS-03, tabs and the connection list) shows every session state; LoggingOn uses the connecting color
/// (review fix U1: a state without a trigger made the dot disappear).
/// </summary>
public sealed class StatusDotStyleTests
{
    [Fact]
    public void EverySessionState_ShowsTheDot_AndLoggingOnUsesTheConnectingColor()
    {
        var styles = SourceTree.Xaml("src", "RemoteView.App", "Themes", "Styles.xaml");
        var style = styles.Descendants(SourceTree.Presentation + "Style")
            .Single(element => (string?)element.Attribute("TargetType") == "{x:Type controls:StatusDot}");
        var triggers = style.Element(SourceTree.Presentation + "Style.Triggers")!.Elements(SourceTree.Presentation + "Trigger")
            .ToDictionary(
                trigger => ((string)trigger.Attribute("Value")!).Replace("{x:Static sessions:SessionState.", string.Empty, StringComparison.Ordinal).TrimEnd('}'),
                trigger => trigger.Elements(SourceTree.Presentation + "Setter").ToDictionary(setter => (string)setter.Attribute("Property")!, setter => (string)setter.Attribute("Value")!),
                StringComparer.Ordinal);

        foreach (var state in Enum.GetNames<Core.Sessions.SessionState>())
        {
            var setters = Assert.Contains(state, triggers);
            Assert.Equal("Visible", setters["Visibility"]);
        }

        Assert.Equal("{DynamicResource RV.Color.Status.Connecting}", triggers["LoggingOn"]["Foreground"]);
        Assert.Equal(triggers["Connecting"]["Foreground"], triggers["LoggingOn"]["Foreground"]);
    }
}

/// <summary>
/// User decisions 2026-12-21 (DESIGN-SYSTEM §2.6, GR.md §5.7, §9.6): an in-app session never leads to the browser — no
/// status screen offers [브라우저로 열기] (review fix n4: the emergency browser window is the session actions' only) — while
/// [다시 연결] is the accent exactly when <see cref="Sessions.SessionViewModel.IsReconnectPrimary"/> says so (the view
/// model tests pin which problem has which main button).
/// </summary>
public sealed class SessionStatusButtonTests
{
    private static readonly XNamespace Ui = "http://schemas.lepo.co/wpfui/2022/xaml";

    /// <summary>
    /// Review fix n4 of 2026-12-21: the status screen has no [브라우저로 열기] — no button, no binding to such a command — and
    /// the view model offers none (the session actions keep theirs).
    /// </summary>
    [Fact]
    public void StatusScreen_HasNoOpenInBrowser_AndReconnectFollowsTheViewModel()
    {
        var view = SourceTree.Xaml("src", "RemoteView.App", "Views", "Sessions", "SessionView.xaml");
        var buttons = view.Descendants(Ui + "Button")
            .Where(button => button.Attribute("AutomationProperties.AutomationId") is not null)
            .ToDictionary(button => (string)button.Attribute("AutomationProperties.AutomationId")!, StringComparer.Ordinal);

        Assert.DoesNotContain("SessionStatus.OpenInBrowser", buttons.Keys);
        Assert.DoesNotContain(view.Descendants().Attributes(), attribute => attribute.Value.Contains("OpenInBrowser", StringComparison.Ordinal));
        var members = typeof(Sessions.SessionViewModel).GetMembers().Select(member => member.Name).ToList();
        Assert.DoesNotContain("ShowsOpenInBrowser", members);
        Assert.DoesNotContain("OpenInBrowserCommand", members);
        Assert.DoesNotContain(nameof(Sessions.SessionWorkspace.OpenInBrowser), typeof(Sessions.ISessionActions).GetMethods().Select(method => method.Name));
        Assert.Contains(typeof(ViewModels.Modals.SessionActionsViewModel).GetProperties(), property => property.Name == "OpenInBrowserCommand"); // The emergency way stays.

        // [다시 연결] follows the view model: the accent when IsReconnectPrimary, a secondary button otherwise.
        var reconnectStyle = ((string)buttons["SessionStatus.Reconnect"].Attribute("Style")!)
            .Replace("{StaticResource ", string.Empty, StringComparison.Ordinal).TrimEnd('}');
        var style = view.Descendants(SourceTree.Presentation + "Style")
            .Single(element => (string?)element.Attribute(SourceTree.X + "Key") == reconnectStyle);
        Assert.Equal("{StaticResource RV.Button.Secondary}", (string?)style.Attribute("BasedOn"));
        var trigger = Assert.Single(style.Descendants(SourceTree.Presentation + "DataTrigger"));
        Assert.Equal("{Binding IsReconnectPrimary}", (string?)trigger.Attribute("Binding"));
        var setter = Assert.Single(trigger.Elements(SourceTree.Presentation + "Setter"));
        Assert.Equal("Appearance", (string?)setter.Attribute("Property"));
        Assert.Equal("Primary", (string?)setter.Attribute("Value"));
    }

    /// <summary>
    /// GR.md §9 (2026-12-21, "항상 앱 안"): on a browser window's screens [앱 안에서 다시 열기] is the accent — always — and
    /// comes first (so it gets the first focus); [창으로 이동] is a secondary button now, and [구성 요소 확인] is the accent
    /// only where the view model says so (a missing WebView2 runtime), not for the emergency browser window's missing browser.
    /// </summary>
    [Fact]
    public void ReopenInApp_IsTheAccentAndComesFirst_BringToFrontAndComponentsFollowTheViewModel()
    {
        var view = SourceTree.Xaml("src", "RemoteView.App", "Views", "Sessions", "SessionView.xaml");
        var buttons = view.Descendants(Ui + "Button")
            .Where(button => button.Attribute("AutomationProperties.AutomationId") is not null)
            .ToList();
        var byId = buttons.ToDictionary(button => (string)button.Attribute("AutomationProperties.AutomationId")!, StringComparer.Ordinal);

        Assert.Equal("{StaticResource StatusPrimary}", (string?)byId["SessionStatus.ReopenInApp"].Attribute("Style"));
        Assert.Equal("{Binding ShowsReopenInApp, Converter={StaticResource BoolToVisibility}}", (string?)byId["SessionStatus.ReopenInApp"].Attribute("Visibility"));
        var primary = view.Descendants(SourceTree.Presentation + "Style").Single(element => (string?)element.Attribute(SourceTree.X + "Key") == "StatusPrimary");
        Assert.Contains(primary.Elements(SourceTree.Presentation + "Setter"), setter => (string?)setter.Attribute("Property") == "Appearance" && (string?)setter.Attribute("Value") == "Primary");

        Assert.Equal("{StaticResource RV.Button.Secondary}", (string?)byId["SessionStatus.BringToFront"].Attribute("Style"));

        Assert.Equal("{StaticResource StatusComponents}", (string?)byId["SessionStatus.Components"].Attribute("Style"));
        var components = view.Descendants(SourceTree.Presentation + "Style").Single(element => (string?)element.Attribute(SourceTree.X + "Key") == "StatusComponents");
        Assert.Equal("{StaticResource RV.Button.Secondary}", (string?)components.Attribute("BasedOn"));
        Assert.Equal("{Binding IsComponentsPrimary}", (string?)Assert.Single(components.Descendants(SourceTree.Presentation + "DataTrigger")).Attribute("Binding"));

        // The order of the status buttons: [앱 안에서 다시 열기] first, then the Tailscale ones of VP-03 (DESIGN-SYSTEM §2.7),
        // [닫기] last of the ended screens and [취소] — the connecting screen's, in the same row since VP-03 — after it.
        var row = byId["SessionStatus.ReopenInApp"].Parent!;
        var order = row.Elements(Ui + "Button").Select(button => (string?)button.Attribute("AutomationProperties.AutomationId")).ToList();
        Assert.Equal(
            [
                "SessionStatus.ReopenInApp", "SessionStatus.BringToFront", "SessionStatus.Components", "SessionStatus.OpenTailscale",
                "SessionStatus.DownloadTailscale", "SessionStatus.Reconnect", "SessionStatus.RemoteAccessGuide", "SessionStatus.Edit",
                "SessionStatus.Close", "SessionStatus.Cancel",
            ],
            order);
    }

    /// <summary>
    /// VP-03 (DESIGN-SYSTEM §2.7, user decision 2026-12-21): [Tailscale 열기] and [Tailscale 받기] are the accent exactly when the
    /// view model says so (the error screen), [외부 접속 준비] never is — one place, always secondary; the hint box sits under the
    /// Windows description and above the error code; the row shows for the ended screens and the connecting screen
    /// (<c>ShowsStatusButtons</c>), [닫기] only on the ended ones and [취소] only while connecting.
    /// </summary>
    [Fact]
    public void TailscaleButtons_FollowTheViewModel_AndTheHintSitsAboveTheErrorCode()
    {
        var view = SourceTree.Xaml("src", "RemoteView.App", "Views", "Sessions", "SessionView.xaml");
        var byId = view.Descendants()
            .Where(element => element.Attribute("AutomationProperties.AutomationId") is not null)
            .ToDictionary(element => (string)element.Attribute("AutomationProperties.AutomationId")!, StringComparer.Ordinal);

        foreach (var (id, styleKey, primary) in new[]
        {
            ("SessionStatus.OpenTailscale", "StatusOpenTailscale", "{Binding IsOpenTailscalePrimary}"),
            ("SessionStatus.DownloadTailscale", "StatusDownloadTailscale", "{Binding IsDownloadTailscalePrimary}"),
        })
        {
            Assert.Equal("{StaticResource " + styleKey + "}", (string?)byId[id].Attribute("Style"));
            var style = view.Descendants(SourceTree.Presentation + "Style").Single(element => (string?)element.Attribute(SourceTree.X + "Key") == styleKey);
            Assert.Equal("{StaticResource RV.Button.Secondary}", (string?)style.Attribute("BasedOn"));
            var trigger = Assert.Single(style.Descendants(SourceTree.Presentation + "DataTrigger"));
            Assert.Equal(primary, (string?)trigger.Attribute("Binding"));
        }

        Assert.Equal("{StaticResource RV.Button.Secondary}", (string?)byId["SessionStatus.RemoteAccessGuide"].Attribute("Style"));
        Assert.Single(view.Descendants(), element => (string?)element.Attribute("AutomationProperties.AutomationId") == "SessionStatus.RemoteAccessGuide");
        Assert.Equal("{Binding ShowsRemoteAccessGuide, Converter={StaticResource BoolToVisibility}}", (string?)byId["SessionStatus.RemoteAccessGuide"].Attribute("Visibility"));
        // Without a button the row keeps its place (Hidden, one button high): [취소] appears without moving the texts (§2.3).
        var row = byId["SessionStatus.Close"].Parent!;
        Assert.Equal("{Binding ShowsStatusButtons, Converter={StaticResource BoolToVisibility}, ConverterParameter=Hidden}", (string?)row.Attribute("Visibility"));
        Assert.Equal("{StaticResource RV.Size.Control}", (string?)row.Attribute("MinHeight"));
        Assert.Equal("{Binding ShowsStatusActions, Converter={StaticResource BoolToVisibility}}", (string?)byId["SessionStatus.Close"].Attribute("Visibility"));
        Assert.Equal("{Binding CanCancel, Converter={StaticResource BoolToVisibility}}", (string?)byId["SessionStatus.Cancel"].Attribute("Visibility"));

        // The hint box: after the Windows description, before the error code, in the screen's column.
        var column = byId["SessionStatus.Detail"].Parent!.Elements().ToList();
        var detail = column.IndexOf(byId["SessionStatus.Detail"]);
        var code = column.IndexOf(byId["SessionStatus.Code"]);
        var hint = column.FindIndex(element => element.Descendants().Contains(byId["SessionStatus.TailscaleHint"]));
        Assert.True(detail < hint && hint < code, $"The hint box is at {hint}, the description at {detail}, the code at {code}.");
        Assert.Equal("{Binding TailscaleHintText}", (string?)byId["SessionStatus.TailscaleHint"].Attribute("Text"));
    }

    /// <summary>
    /// Review fix n8 of 2026-12-21: the first focus of a status screen (<c>SessionView.FocusContent</c>, also after a session
    /// took the tab's place) tries the buttons in the order of the button row — so the first one is the main one — without
    /// [편집] and [닫기] (a stray Enter must not close the tab), and [취소] of the connecting screen last (VP-03: after
    /// [Tailscale 열기|받기], so Enter never ends the attempt). A button added to the row must be added there too (or left
    /// out on purpose here).
    /// </summary>
    [Fact]
    public void FirstFocus_FollowsTheButtonOrder_WithoutEditOrClose()
    {
        var view = SourceTree.Xaml("src", "RemoteView.App", "Views", "Sessions", "SessionView.xaml");
        var row = view.Descendants(Ui + "Button")
            .Single(button => (string?)button.Attribute("AutomationProperties.AutomationId") == "SessionStatus.ReopenInApp")
            .Parent!;
        var named = view.Descendants(Ui + "Button")
            .Where(button => button.Attribute(SourceTree.X + "Name") is not null)
            .ToDictionary(button => (string)button.Attribute(SourceTree.X + "Name")!, button => (string?)button.Attribute("AutomationProperties.AutomationId"), StringComparer.Ordinal);
        var expected = row.Elements(Ui + "Button")
            .Select(button => (string?)button.Attribute("AutomationProperties.AutomationId"))
            .Where(id => id is not ("SessionStatus.Edit" or "SessionStatus.Close"))
            .ToList();
        Assert.Equal("SessionStatus.Cancel", expected[^1]); // The connecting screen's [취소] is the row's last button.

        var code = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "Views", "Sessions", "SessionView.xaml.cs"));
        var method = code.IndexOf("public void FocusContent()", StringComparison.Ordinal);
        Assert.True(method > 0, "SessionView.FocusContent was not found.");
        var start = code.IndexOf("new Control[] {", method, StringComparison.Ordinal);
        var end = code.IndexOf('}', start);
        Assert.True(start > method && end > start, "FocusContent's button list was not found.");
        var tried = code[(start + "new Control[] {".Length)..end]
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(name => Assert.Contains(name, named))
            .ToList();

        Assert.Equal(expected, tried);
    }
}

/// <summary>
/// DESIGN-SYSTEM §3.3 (2026-12-24). Tab and screen readers follow the order of the form row's template, so the input comes
/// before the link on its label line: with the link first, Tab from the name skipped the host for [Tailscale 기기], whose
/// tooltip then covered the host. The hint and the error of a form wrap between words only.
/// </summary>
public sealed class FormFieldStyleTests
{
    private static readonly XNamespace Controls = "clr-namespace:RemoteView.App.Controls";

    [Fact]
    public void Input_ComesBeforeTheAccessoryOfItsLabelLine()
    {
        var template = Styles().Descendants(SourceTree.Presentation + "ControlTemplate")
            .Single(element => (string?)element.Attribute("TargetType") == "{x:Type controls:FormField}");

        // The input's presenter names no content (it takes the control's Content).
        var presenters = template.Descendants(SourceTree.Presentation + "ContentPresenter").ToList();
        Assert.Equal([null, "{TemplateBinding Accessory}"], presenters.Select(presenter => (string?)presenter.Attribute("Content")));
        Assert.Same(presenters[0].Parent, presenters[1].Parent);

        // Nothing that would change the order again.
        Assert.DoesNotContain(template.Descendants().Attributes(), attribute => attribute.Name.LocalName is "KeyboardNavigation.TabIndex" or "TabIndex" or "Panel.ZIndex");
    }

    /// <summary>Another element with one of these styles would compile and fail only when its view opens.</summary>
    [Theory]
    [InlineData("RV.FormHint")]
    [InlineData("RV.FormError")]
    public void HintAndError_WrapBetweenWords_WhereverTheyAreUsed(string key)
    {
        var style = Styles().Descendants(SourceTree.Presentation + "Style").Single(element => (string?)element.Attribute(SourceTree.X + "Key") == key);
        Assert.Equal("{x:Type controls:KeepAllText}", (string?)style.Attribute("TargetType"));

        var users = SourceTree.Files(Path.Combine("src", "RemoteView.App"), "*.xaml")
            .SelectMany(file => XDocument.Load(file).Descendants())
            .Where(element => (string?)element.Attribute("Style") == "{StaticResource " + key + "}")
            .ToList();
        Assert.NotEmpty(users);
        Assert.All(users, user => Assert.Equal(Controls + "KeepAllText", user.Name));
    }

    private static XDocument Styles() => SourceTree.Xaml("src", "RemoteView.App", "Themes", "Styles.xaml");
}

/// <summary>
/// DESIGN-SYSTEM §4.1 (snapshot review 2026-12-19): WPF-UI's dark placeholder text is brighter than the secondary text,
/// so "예: 웹 서버 1" read like an entered value. The dark tokens give WPF-UI's placeholder key the Fluent disabled text
/// color, through a brush whose color follows the WPF-UI theme (the pattern of RV.Color.Accent; a StaticResource alias
/// of RV.Color.TextDisabled drew the placeholder with another brush). The light tokens leave WPF-UI's own value, which
/// is already fainter than the secondary text; high contrast loads the light tokens and keeps WPF-UI's value too.
/// </summary>
public sealed class PlaceholderTokenTests
{
    private const string PlaceholderKey = "TextControlPlaceholderForeground";

    [Fact]
    public void DarkPlaceholderText_UsesTheDisabledTextColor_AndLightKeepsWpfUi()
    {
        var dark = Elements("Dark");
        var light = Elements("Light");

        var brush = Assert.Single(dark, element => Key(element) == PlaceholderKey);
        Assert.Equal(SourceTree.Presentation + "SolidColorBrush", brush.Name);
        Assert.Equal("{DynamicResource TextFillColorDisabled}", (string?)brush.Attribute("Color"));
        Assert.DoesNotContain(light, element => Key(element) == PlaceholderKey);
        Assert.DoesNotContain(dark.Concat(light), element => element.Name == SourceTree.Presentation + "StaticResource");
    }

    private static List<XElement> Elements(string theme) =>
        [.. SourceTree.Xaml("src", "RemoteView.App", "Themes", $"Tokens.{theme}.xaml").Root!.Elements()];

    private static string? Key(XElement element) => (string?)element.Attribute(SourceTree.X + "Key");
}

/// <summary>
/// DESIGN-SYSTEM §4 (no hardcoded values, review fix U6): tooltip delays and offsets in every XAML file of the app come
/// from the RV.ToolTip tokens, not from literal numbers.
/// </summary>
public sealed class DesignTokenUsageTests
{
    private static readonly string[] ToolTipTimingProperties =
    [
        "ToolTipService.InitialShowDelay", "ToolTipService.BetweenShowDelay", "ToolTipService.ShowDuration",
        "ToolTipService.HorizontalOffset", "ToolTipService.VerticalOffset",
    ];

    [Fact]
    public void ToolTipDelaysAndOffsets_UseTokens()
    {
        var literals = new List<string>();
        foreach (var file in SourceTree.Files(Path.Combine("src", "RemoteView.App"), "*.xaml"))
        {
            var document = XDocument.Load(file);
            foreach (var element in document.Descendants())
            {
                foreach (var property in ToolTipTimingProperties)
                {
                    // An attribute (ToolTipService.InitialShowDelay="400") or a style setter (Property=… Value=…).
                    var value = element.Attribute(property)?.Value
                        ?? ((string?)element.Attribute("Property") == property ? (string?)element.Attribute("Value") : null);
                    if (value is not null && !value.StartsWith("{StaticResource RV.", StringComparison.Ordinal))
                    {
                        literals.Add($"{Path.GetFileName(file)}: {property}=\"{value}\"");
                    }
                }
            }
        }

        Assert.True(literals.Count == 0, "Literal tooltip timing (use the RV.ToolTip tokens): " + string.Join("; ", literals));
    }

    [Fact]
    public void Tokens_DefineTheToolTipAndDragValues()
    {
        var tokens = SourceTree.Xaml("src", "RemoteView.App", "Themes", "Tokens.xaml");
        var keys = tokens.Root!.Elements().Select(element => (string?)element.Attribute(SourceTree.X + "Key")).OfType<string>().ToHashSet(StringComparer.Ordinal);

        Assert.Contains("RV.ToolTip.Delay", keys);
        Assert.Contains("RV.ToolTip.TabDelay", keys);
        Assert.Contains("RV.ToolTip.Offset", keys);
        Assert.Contains("RV.Size.DragAutoScrollZone", keys);
    }
}

/// <summary>
/// SH-01 ("각 버튼에 툴팁(이름+단축키)") and SS-10 ("세션에서 포커스를 빼는 단축키를 안내한다"): the shortcut shown in every
/// sidebar tooltip and in the settings list is the key binding the main window really has, and the settings list names
/// the focus release hotkey the RDP control is given (Ctrl+Alt+←, RdpSettingsMapper HotKeyFocusReleaseLeft = VK_LEFT).
/// </summary>
public sealed class ShortcutConsistencyTests
{
    [Fact]
    public void SidebarTooltipsAndSettingsList_ShowTheMainWindowKeyBindings()
    {
        var bindings = MainWindowBindings();
        var app = new TestApp();
        var shell = app.CreateShell();
        var settings = Settings();

        var sidebar = new Dictionary<string, SidebarItemViewModel>(StringComparer.Ordinal)
        {
            ["OpenConnectionsCommand"] = shell.Connections,
            ["NewConnectionCommand"] = shell.NewConnection,
            ["QuickConnectCommand"] = shell.QuickConnect,
            ["OpenLayoutCommand"] = shell.Layout,
            ["OpenSessionActionsCommand"] = shell.SessionActions,
            ["ToggleFullScreenCommand"] = shell.FullScreen,
            ["OpenSettingsCommand"] = shell.Settings,
        };
        foreach (var (command, item) in sidebar)
        {
            var gesture = Assert.Contains(command, bindings);
            Assert.Equal(gesture, item.Shortcut);
            Assert.EndsWith($"({gesture})", item.ToolTip, StringComparison.Ordinal);
            Assert.Contains(settings.Shortcuts, entry => entry.Action == item.Label && string.Join("+", entry.Keys) == gesture);
        }

        var tabs = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["NextTabCommand"] = Strings.Shortcuts_NextTab,
            ["PreviousTabCommand"] = Strings.Shortcuts_PreviousTab,
            ["CloseTabCommand"] = Strings.Shortcuts_CloseTab,
        };
        foreach (var (command, action) in tabs)
        {
            var gesture = Assert.Contains(command, bindings);
            Assert.Contains(settings.Shortcuts, entry => entry.Action == action && string.Join("+", entry.Keys) == gesture);
        }
    }

    [Fact]
    public void SettingsList_NamesTheFocusReleaseHotkey()
    {
        var settings = Settings();

        var release = Assert.Single(settings.Shortcuts, entry => entry.Action == Strings.Shortcuts_ReleaseFocus);

        Assert.Equal(["Ctrl", "Alt", "←"], release.Keys);
        Assert.Contains("Ctrl+Alt+←", Strings.Settings_ShortcutsHint2, StringComparison.Ordinal);
    }

    /// <summary>KeyBinding command name → gesture as the app writes it ("Ctrl+K", "Ctrl+.", "F11", "Ctrl+Shift+Tab").</summary>
    private static IReadOnlyDictionary<string, string> MainWindowBindings()
    {
        var document = SourceTree.Xaml("src", "RemoteView.App", "Views", "MainWindow.xaml");
        var bindings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var binding in document.Descendants(SourceTree.Presentation + "KeyBinding"))
        {
            var command = ((string?)binding.Attribute("Command"))?.Replace("{Binding ", string.Empty, StringComparison.Ordinal).TrimEnd('}').Trim();
            var key = (string?)binding.Attribute("Key");
            if (command is null || key is null)
            {
                continue;
            }

            var modifiers = ((string?)binding.Attribute("Modifiers"))?.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];
            var parts = modifiers.Select(modifier => modifier == "Control" ? "Ctrl" : modifier).ToList();
            parts.Add(key switch
            {
                "OemPeriod" => ".",
                "OemComma" => ",",
                _ => key,
            });
            bindings[command] = string.Join("+", parts);
        }

        return bindings;
    }

    private static SettingsViewModel Settings() => new TestApp().CreateSettings();
}

/// <summary>
/// Review fix m3: the UI test switch REMOTEVIEW_TEST_HOST_PROBE (sessions never connect) is read from the environment in
/// Debug builds only — a variable left in a user's environment cannot change a Release build — and the app logs a
/// warning at startup while it is on.
/// </summary>
public sealed class TestSwitchTests
{
    [Fact]
    public void HostProbe_IsReadInDebugBuildsOnly_AndLoggedAsAWarning()
    {
        var lines = SourceTree.Lines("src", "RemoteView.App", "TestSwitches.cs");
        var debug = Array.FindIndex(lines, line => line.Trim() == "#if DEBUG");
        var otherwise = Array.FindIndex(lines, line => line.Trim() == "#else");
        var end = Array.FindIndex(lines, line => line.Trim() == "#endif");
        var reads = lines.Select((line, index) => (line, index))
            .Where(entry => entry.line.Contains("Environment.GetEnvironmentVariable", StringComparison.Ordinal))
            .Select(entry => entry.index)
            .ToList();

        Assert.True(debug >= 0 && debug < otherwise && otherwise < end, "TestSwitches.cs needs #if DEBUG … #else … #endif.");
        Assert.NotEmpty(reads);
        Assert.All(reads, index => Assert.InRange(index, debug, otherwise));
        Assert.Contains(lines[otherwise..end], line => line.Contains("HostProbe => false", StringComparison.Ordinal));
        Assert.Equal(TestSwitches.HostProbe, Environment.GetEnvironmentVariable(TestSwitches.HostProbeVariable) == "1"); // This test build is Debug.

        var startup = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "App.xaml.cs"));
        var warning = startup.IndexOf("if (TestSwitches.HostProbe)", StringComparison.Ordinal);
        Assert.True(warning >= 0 && startup.IndexOf("LogWarning", warning, StringComparison.Ordinal) > warning, "App.Start must log a warning when the switch is on.");
    }

    /// <summary>
    /// M4 step 6: REMOTEVIEW_TEST_FILE_DIALOG (file dialogs answered from a script file) is off in Release builds, the
    /// scripted dialogs exist only in Debug builds, and the app logs a warning while the switch is on.
    /// </summary>
    [Fact]
    public void FileDialogScript_IsDebugOnly_AndLoggedAsAWarning()
    {
        var lines = SourceTree.Lines("src", "RemoteView.App", "TestSwitches.cs");
        var otherwise = Array.FindIndex(lines, line => line.Trim() == "#else");
        var end = Array.FindIndex(lines, line => line.Trim() == "#endif");
        Assert.Contains(lines[otherwise..end], line => line.Contains("FileDialogScript => null", StringComparison.Ordinal));
        Assert.Equal(
            TestSwitches.FileDialogScript,
            Environment.GetEnvironmentVariable(TestSwitches.FileDialogScriptVariable) is { Length: > 0 } value && !string.IsNullOrWhiteSpace(value) ? value : null);

        var scripted = SourceTree.Lines("src", "RemoteView.App", "Services", "ScriptedFileDialogService.cs");
        Assert.Equal("#if DEBUG", scripted.First(line => line.Length > 0).Trim());
        Assert.Equal("#endif", scripted.Last(line => line.Length > 0).Trim());

        var services = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "AppServices.cs"));
        var debug = services.IndexOf("#if DEBUG", StringComparison.Ordinal);
        var registration = services.IndexOf("new ScriptedFileDialogService", StringComparison.Ordinal);
        Assert.True(debug >= 0 && registration > debug && services.IndexOf("#endif", debug, StringComparison.Ordinal) > registration);

        var startup = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "App.xaml.cs"));
        var warning = startup.IndexOf("if (TestSwitches.FileDialogScript is not null)", StringComparison.Ordinal);
        Assert.True(warning >= 0 && startup.IndexOf("LogWarning", warning, StringComparison.Ordinal) > warning, "App.Start must log a warning when the switch is on.");
    }

    /// <summary>
    /// M4 step 6b: REMOTEVIEW_TEST_IMPORT_HOLD (the mRemoteNG import waits at its progress step) is off in Release builds,
    /// the holding importer exists only in Debug builds, and the app logs a warning while the switch is on.
    /// </summary>
    [Fact]
    public void ImportHold_IsDebugOnly_AndLoggedAsAWarning()
    {
        var lines = SourceTree.Lines("src", "RemoteView.App", "TestSwitches.cs");
        var otherwise = Array.FindIndex(lines, line => line.Trim() == "#else");
        var end = Array.FindIndex(lines, line => line.Trim() == "#endif");
        Assert.Contains(lines[otherwise..end], line => line.Contains("ImportHold => null", StringComparison.Ordinal));
        Assert.Equal(
            TestSwitches.ImportHold,
            Environment.GetEnvironmentVariable(TestSwitches.ImportHoldVariable) is { Length: > 0 } value && !string.IsNullOrWhiteSpace(value) ? value : null);

        var held = SourceTree.Lines("src", "RemoteView.App", "Services", "HeldMremoteNgImporter.cs");
        Assert.Equal("#if DEBUG", held.First(line => line.Length > 0).Trim());
        Assert.Equal("#endif", held.Last(line => line.Length > 0).Trim());

        var services = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "AppServices.cs"));
        var registration = services.IndexOf("new HeldMremoteNgImporter", StringComparison.Ordinal);
        Assert.True(registration > 0, "AppServices registers the holding importer.");
        var debug = services.LastIndexOf("#if DEBUG", registration, StringComparison.Ordinal);
        Assert.True(debug >= 0 && registration > debug && services.IndexOf("#endif", debug, StringComparison.Ordinal) > registration);

        var startup = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "App.xaml.cs"));
        var warning = startup.IndexOf("if (TestSwitches.ImportHold is not null)", StringComparison.Ordinal);
        Assert.True(warning >= 0 && startup.IndexOf("LogWarning", warning, StringComparison.Ordinal) > warning, "App.Start must log a warning when the switch is on.");
    }

    /// <summary>
    /// GR step 2a: REMOTEVIEW_TEST_BROWSER (simulated browser windows) and REMOTEVIEW_TEST_COMPONENTS (components reported
    /// missing) are off in Release builds, their stand-ins exist only in Debug builds and never start a process, and the
    /// app logs a warning while they are on.
    /// </summary>
    [Fact]
    public void GoogleRemoteSwitches_AreDebugOnly_StartNoProcess_AndAreLoggedAsWarnings()
    {
        var lines = SourceTree.Lines("src", "RemoteView.App", "TestSwitches.cs");
        var otherwise = Array.FindIndex(lines, line => line.Trim() == "#else");
        var end = Array.FindIndex(lines, line => line.Trim() == "#endif");
        Assert.Contains(lines[otherwise..end], line => line.Contains("Browser => null", StringComparison.Ordinal));
        Assert.Contains(lines[otherwise..end], line => line.Contains("MissingComponents => null", StringComparison.Ordinal));
        Assert.Equal(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TestSwitches.BrowserVariable)), TestSwitches.Browser is not null);

        foreach (var (folder, file) in new[] { ("GoogleRemote", "TestExternalWindows.cs"), ("Services", "TestComponentProbe.cs") })
        {
            var source = SourceTree.Lines("src", "RemoteView.App", folder, file);
            Assert.Equal("#if DEBUG", source.First(line => line.Length > 0).Trim());
            Assert.Equal("#endif", source.Last(line => line.Length > 0).Trim());
            Assert.DoesNotContain(source, line => line.Contains("Process.", StringComparison.Ordinal));
        }

        var services = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "AppServices.cs"));
        foreach (var registration in new[] { "new TestExternalWindows", "new TestComponentProbe" })
        {
            var index = services.IndexOf(registration, StringComparison.Ordinal);
            Assert.True(index > 0, $"AppServices creates {registration}.");
            var debug = services.LastIndexOf("#if DEBUG", index, StringComparison.Ordinal);
            Assert.True(debug >= 0 && services.IndexOf("#endif", debug, StringComparison.Ordinal) > index, $"{registration} is Debug-only.");
        }

        var startup = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "App.xaml.cs"));
        foreach (var check in new[] { "if (TestSwitches.Browser is", "if (TestSwitches.MissingComponents is" })
        {
            var warning = startup.IndexOf(check, StringComparison.Ordinal);
            Assert.True(warning >= 0 && startup.IndexOf("LogWarning", warning, StringComparison.Ordinal) > warning, "App.Start must log a warning when the switch is on.");
        }
    }

    /// <summary>
    /// GR step 2b: REMOTEVIEW_TEST_CLIPBOARD (the app's own clipboard for UI tests) is off in Release builds, its stand-in
    /// exists only in Debug builds and never touches the system clipboard nor logs the text, and the app logs a warning
    /// while it is on.
    /// </summary>
    [Fact]
    public void ClipboardSwitch_IsDebugOnly_LeavesTheSystemClipboardAlone_AndIsLoggedAsAWarning()
    {
        var lines = SourceTree.Lines("src", "RemoteView.App", "TestSwitches.cs");
        var otherwise = Array.FindIndex(lines, line => line.Trim() == "#else");
        var end = Array.FindIndex(lines, line => line.Trim() == "#endif");
        Assert.Contains(lines[otherwise..end], line => line.Contains("Clipboard => null", StringComparison.Ordinal));
        Assert.Equal(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TestSwitches.ClipboardVariable)), TestSwitches.Clipboard is not null);

        var stand = SourceTree.Lines("src", "RemoteView.App", "Services", "TestClipboardText.cs");
        Assert.Equal("#if DEBUG", stand.First(line => line.Length > 0).Trim());
        Assert.Equal("#endif", stand.Last(line => line.Length > 0).Trim());
        Assert.DoesNotContain(stand, line => line.Contains("Clipboard.", StringComparison.Ordinal) || line.Contains("System.Windows", StringComparison.Ordinal));

        var services = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "AppServices.cs"));
        var registration = services.IndexOf("new TestClipboardText", StringComparison.Ordinal);
        Assert.True(registration > 0, "AppServices creates the test clipboard.");
        var debug = services.LastIndexOf("#if DEBUG", registration, StringComparison.Ordinal);
        Assert.True(debug >= 0 && services.IndexOf("#endif", debug, StringComparison.Ordinal) > registration, "The test clipboard is Debug-only.");

        var startup = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "App.xaml.cs"));
        var warning = startup.IndexOf("if (TestSwitches.Clipboard is not null)", StringComparison.Ordinal);
        Assert.True(warning >= 0 && startup.IndexOf("LogWarning", warning, StringComparison.Ordinal) > warning, "App.Start must log a warning when the switch is on.");
    }

    /// <summary>
    /// M8 step 2a (docs/plans/VPN.md §5.7): REMOTEVIEW_TEST_TAILSCALE (this PC's Tailscale described by the test) and
    /// REMOTEVIEW_TEST_RDP_HOST (a fixed Remote Desktop answer) are off in Release builds, their stand-ins exist only in
    /// Debug builds and never start a process, and the app logs a warning while they are on.
    /// </summary>
    [Fact]
    public void TailscaleSwitches_AreDebugOnly_StartNoProcess_AndAreLoggedAsWarnings()
    {
        var lines = SourceTree.Lines("src", "RemoteView.App", "TestSwitches.cs");
        var otherwise = Array.FindIndex(lines, line => line.Trim() == "#else");
        var end = Array.FindIndex(lines, line => line.Trim() == "#endif");
        Assert.Contains(lines[otherwise..end], line => line.Contains("Tailscale => null", StringComparison.Ordinal));
        Assert.Contains(lines[otherwise..end], line => line.Contains("RdpHost => null", StringComparison.Ordinal));
        Assert.Equal(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TestSwitches.TailscaleVariable)), TestSwitches.Tailscale is not null);
        Assert.Equal(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TestSwitches.RdpHostVariable)), TestSwitches.RdpHost is not null);

        foreach (var file in new[] { "TestTailscale.cs", "TestRemoteDesktopHostProbe.cs" })
        {
            var source = SourceTree.Lines("src", "RemoteView.App", "Services", file);
            Assert.Equal("#if DEBUG", source.First(line => line.Length > 0).Trim());
            Assert.Equal("#endif", source.Last(line => line.Length > 0).Trim());
            Assert.DoesNotContain(source, line => line.Contains("Process", StringComparison.Ordinal) || line.Contains("Registry", StringComparison.Ordinal));
        }

        var services = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "AppServices.cs"));
        foreach (var registration in new[] { "new TestTailscale", "new TestRemoteDesktopHostProbe" })
        {
            var index = services.IndexOf(registration, StringComparison.Ordinal);
            Assert.True(index > 0, $"AppServices creates {registration}.");
            var debug = services.LastIndexOf("#if DEBUG", index, StringComparison.Ordinal);
            Assert.True(debug >= 0 && services.IndexOf("#endif", debug, StringComparison.Ordinal) > index, $"{registration} is Debug-only.");
        }

        var startup = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "App.xaml.cs"));
        foreach (var check in new[] { "if (TestSwitches.Tailscale is", "if (TestSwitches.RdpHost is" })
        {
            var warning = startup.IndexOf(check, StringComparison.Ordinal);
            Assert.True(warning >= 0 && startup.IndexOf("LogWarning", warning, StringComparison.Ordinal) > warning, $"App.Start must log a warning when '{check}' is on.");
        }
    }
}

/// <summary>
/// GR step 3: REMOTEVIEW_TEST_GOOGLE_START (in-app sessions open about:blank, and simulated outcomes), REMOTEVIEW_TEST_ASSEMBLY_LOG
/// (assembly loads logged) and REMOTEVIEW_TEST_DEVTOOLS (in-app DevTools) are off in Release builds, the simulating control
/// exists only in Debug builds and is made only there, and the app logs a warning while a switch is on.
/// </summary>
public sealed class InAppTestSwitchTests
{
    [Fact]
    public void InAppSwitches_AreDebugOnly_AndLoggedAsWarnings()
    {
        var lines = SourceTree.Lines("src", "RemoteView.App", "TestSwitches.cs");
        var otherwise = Array.FindIndex(lines, line => line.Trim() == "#else");
        var end = Array.FindIndex(lines, line => line.Trim() == "#endif");
        Assert.Contains(lines[otherwise..end], line => line.Contains("GoogleStart => null", StringComparison.Ordinal));
        Assert.Contains(lines[otherwise..end], line => line.Contains("AssemblyLog => false", StringComparison.Ordinal));
        Assert.Contains(lines[otherwise..end], line => line.Contains("WebViewDevTools => false", StringComparison.Ordinal));
        Assert.Contains(lines[otherwise..end], line => line.Contains("WebViewStartHold => null", StringComparison.Ordinal));
        Assert.Equal(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TestSwitches.GoogleStartVariable)), TestSwitches.GoogleStart is not null);

        // Re-review m3: the start hold lives in the real control, inside a Debug-only block.
        var real = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "GoogleRemote", "WebViewControl.cs"));
        foreach (var name in new[] { "await HoldStartForTestAsync();", "private async Task HoldStartForTestAsync()" })
        {
            var at = real.IndexOf(name, StringComparison.Ordinal);
            Assert.True(at > 0, $"WebViewControl has '{name}'.");
            var opened = real.LastIndexOf("#if DEBUG", at, StringComparison.Ordinal);
            var closed = real.LastIndexOf("#endif", at, StringComparison.Ordinal);
            Assert.True(opened > closed, $"'{name}' is inside #if DEBUG.");
        }

        var control = SourceTree.Lines("src", "RemoteView.App", "GoogleRemote", "WebViewTestControl.cs");
        Assert.Equal("#if DEBUG", control.First(line => line.Length > 0).Trim());
        Assert.Equal("#endif", control.Last(line => line.Length > 0).Trim());

        var factory = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "GoogleRemote", "GoogleRemoteSessionFactory.cs"));
        var made = factory.IndexOf("new WebViewTestControl", StringComparison.Ordinal);
        Assert.True(made > 0, "The factory makes the simulating control.");
        var debug = factory.LastIndexOf("#if DEBUG", made, StringComparison.Ordinal);
        Assert.True(debug >= 0 && factory.IndexOf("#endif", debug, StringComparison.Ordinal) > made, "The simulating control is Debug-only.");

        var startup = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "App.xaml.cs"));
        foreach (var check in new[] { "if (TestSwitches.GoogleStart is", "if (TestSwitches.AssemblyLog)", "if (TestSwitches.WebViewDevTools)", "if (TestSwitches.WebViewStartHold is" })
        {
            var warning = startup.IndexOf(check, StringComparison.Ordinal);
            Assert.True(warning >= 0 && startup.IndexOf("LogWarning", warning, StringComparison.Ordinal) > warning, $"App.Start must log a warning when '{check}' is on.");
        }
    }

    /// <summary>The test start page is about:blank whatever the switch says: no value of it can open Google.</summary>
    [Fact]
    public void GoogleStart_NeverOpensGoogle()
    {
        var factory = string.Join('\n', SourceTree.Lines("src", "RemoteView.App", "GoogleRemote", "GoogleRemoteSessionFactory.cs"));
        Assert.Contains("TestSwitches.GoogleStart is null ? null : WebViewPolicy.BlankPage", factory, StringComparison.Ordinal);
        Assert.Equal("about:blank", GoogleRemote.WebViewPolicy.BlankPage);
    }
}

/// <summary>
/// Review fix 2b m4 (CLAUDE.md rule 7, GR.md §5.8): view models and the session layer reach the clipboard only through
/// <c>IClipboardText</c> — their sources never name the WPF clipboard nor import <c>System.Windows</c> (where it lives).
/// <c>System.Windows.Input</c> (ICommand) is allowed. The assembly check (<c>ArchitectureTests</c>) sees types; this sees
/// what a <c>using</c> would let slip into a method body.
/// </summary>
public sealed class MvvmSourceTests
{
    /// <summary>A using directive of the <c>System.Windows</c> namespace itself (plain, global, static or aliased).</summary>
    private const string UsingSystemWindows = @"^(global\s+)?using\s+(static\s+)?(\w+\s*=\s*)?System\.Windows\s*;";

    [Fact]
    public void ViewModelAndSessionSources_NeverNameTheWpfClipboardOrImportSystemWindows()
    {
        var violations = new List<string>();
        var files = 0;
        foreach (var folder in new[] { "ViewModels", "Sessions" })
        {
            foreach (var file in SourceTree.Files(Path.Combine("src", "RemoteView.App", folder), "*.cs"))
            {
                files++;
                var number = 0;
                foreach (var line in File.ReadLines(file))
                {
                    number++;
                    var code = line.Trim();
                    if (code.Contains("System.Windows.Clipboard", StringComparison.Ordinal)
                        || System.Text.RegularExpressions.Regex.IsMatch(code, UsingSystemWindows))
                    {
                        violations.Add($"{Path.GetFileName(file)}:{number}: {code}");
                    }
                }
            }
        }

        Assert.True(files > 20, $"Only {files} sources were found: the folders were not read.");
        Assert.True(violations.Count == 0, "View model and session sources must not use the WPF clipboard: " + string.Join("; ", violations));
    }

    [Theory]
    [InlineData("using System.Windows;", true)]
    [InlineData("global using System.Windows;", true)]
    [InlineData("using static System.Windows;", true)]
    [InlineData("using Wpf = System.Windows;", true)]
    [InlineData("using System.Windows.Input;", false)]
    [InlineData("using System.Windows.Threading;", false)]
    [InlineData("// using System.Windows; would not compile here", false)]
    public void TheUsingRule_MatchesOnlyTheSystemWindowsNamespaceItself(string code, bool matches) =>
        Assert.Equal(matches, System.Text.RegularExpressions.Regex.IsMatch(code, UsingSystemWindows));
}

/// <summary>
/// Every icon name in the app's XAML (Symbol="…" and style setters of Symbol) is a WPF-UI SymbolRegular value: a wrong
/// name would only fail when the XAML loads (a crash when that screen opens), so it is checked here at build time.
/// </summary>
public sealed class XamlSymbolTests
{
    [Fact]
    public void EverySymbolName_IsAWpfUiSymbol()
    {
        var unknown = new List<string>();
        var count = 0;
        foreach (var file in SourceTree.Files(Path.Combine("src", "RemoteView.App"), "*.xaml"))
        {
            foreach (var element in XDocument.Load(file).Descendants())
            {
                var value = element.Attribute("Symbol")?.Value
                    ?? ((string?)element.Attribute("Property") == "Symbol" ? (string?)element.Attribute("Value") : null);
                if (value is null || value.StartsWith('{'))
                {
                    continue;
                }

                count++;
                if (!Enum.TryParse<Wpf.Ui.Controls.SymbolRegular>(value, ignoreCase: false, out var symbol) || !Enum.IsDefined(symbol)
                    || char.IsDigit(value[0]))
                {
                    unknown.Add($"{Path.GetFileName(file)}: {value}");
                }
            }
        }

        Assert.True(count > 20, $"Only {count} symbols were found: the XAML files were not read.");
        Assert.True(unknown.Count == 0, "Unknown WPF-UI symbols: " + string.Join("; ", unknown));
    }
}
