using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RemoteView.App.ViewModels.Modals;

namespace RemoteView.App.Tests;

/// <summary>
/// M8 acceptance criteria that no single class shows (PRD §3.8 VP-01, VP-03, VP-04 and 'VP 공통'; docs/plans/VPN.md D2, D9,
/// D12, §3), checked in the sources of the app: it only reads this PC — no system setting, no service and no Tailscale
/// state is changed —, starts programs from the known places only, and has no new package. And the state icons of the two
/// screens differ in shape and color.
/// </summary>
public sealed class RemoteAccessBoundaryTests
{
    /// <summary>What would change this PC: registry writes, services, the firewall, power and scheduled tasks.</summary>
    private const string ChangesThePc =
        @"\b(CreateSubKey|DeleteSubKey|DeleteSubKeyTree|DeleteValue)\(|\bRegistry\.SetValue\(|\bOpenSubKey\([^)]*,\s*(writable:\s*)?true\b|\bReadWriteSubTree\b" +
        @"|\b(ChangeServiceConfig2?[AW]?|StartService[AW]?|ControlService(Ex[AW]?)?|CreateService[AW]?|DeleteService)\b|\bServiceController\b" +
        @"|\b(netsh|powercfg|schtasks|sc\.exe|reg\.exe|HNetCfg|INetFw\w*|NetFwPolicy2|NetFirewallRule)\b" +
        @"|\bSystemParametersInfo\w*\(";

    /// <summary>VP-01 "앱이 설치·로그인·켜기를 대신하지 않는다", VP-04 "앱은 시스템 설정을 읽기만 하고 바꾸지 않는다".</summary>
    [Fact]
    public void TheApp_ChangesNoSystemSettingNorService()
    {
        Assert.Empty(Matches(ChangesThePc));
    }

    [Theory]
    [InlineData("using var key = root.OpenSubKey(path, writable: true);", true)]
    [InlineData("using var key = root.OpenSubKey(path, true);", true)]
    [InlineData("Registry.SetValue(name, value, 0);", true)]
    [InlineData("root.CreateSubKey(path);", true)]
    [InlineData("private static partial bool StartServiceW(nint service, uint count, nint arguments);", true)]
    [InlineData("new ProcessStartInfo(\"netsh\")", true)]
    [InlineData("using var key = root.OpenSubKey(subKey);", false)]
    [InlineData("set => SetValue(LabelProperty, value);", false)]
    [InlineData("QueryServiceStatus(service, status)", false)]
    public void TheRule_MatchesWhatChangesThePc(string code, bool matches) => Assert.Equal(matches, Regex.IsMatch(code, ChangesThePc));

    /// <summary>
    /// VPN.md D2 and VP-03 ("상태를 바꾸는 명령을 실행하지 않는다"): the only places of the app that start a program — the
    /// emergency browser window, the shell (folders, official pages, two Windows settings pages), the Tailscale app, and the
    /// runner of the one fixed <c>tailscale.exe status --json</c>, which nothing but <c>LocalTailscale</c> uses
    /// (<c>LocalTailscaleTests</c> pins its arguments).
    /// </summary>
    [Fact]
    public void TheApp_StartsProgramsFromTheKnownPlacesOnly()
    {
        var starts = Matches(@"\bnew ProcessStartInfo\(|\bProcess\.Start\(|\bShellExecute\w*\(|\bCreateProcess\w*\(");
        Assert.Equal(
            ["ExternalWindows.cs", "LocalTailscale.cs", "ProcessRunner.cs", "SystemLauncher.cs"],
            starts.Select(match => match.Split(':')[0]).Distinct().Order(StringComparer.Ordinal));

        Assert.StartsWith("LocalTailscale.cs:", Assert.Single(Matches(@"\bnew WindowsProcessRunner\(")), StringComparison.Ordinal);
    }

    /// <summary>
    /// 'VP 공통' "새 NuGet 패키지가 없다" and CLAUDE.md rule 9: the packages the app ships with. A new one needs its reason in
    /// docs/PROGRESS.md ('추가한 패키지 기록') or an ADR — then it goes into this list too.
    /// </summary>
    [Fact]
    public void TheApp_HasOnlyTheRecordedPackages()
    {
        var packages = SourceTree.Files("src", "*.csproj")
            .SelectMany(project => XDocument.Load(project).Descendants("PackageReference")
                .Select(reference => $"{Path.GetFileNameWithoutExtension(project)}: {(string?)reference.Attribute("Include")}"))
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                "RemoteView.App: CommunityToolkit.Mvvm",
                "RemoteView.App: Microsoft.Extensions.DependencyInjection",
                "RemoteView.App: Microsoft.Extensions.Logging.Abstractions",
                "RemoteView.App: Microsoft.Web.WebView2",
                "RemoteView.App: WPF-UI",
                "RemoteView.Infrastructure: Microsoft.Extensions.Logging.Abstractions",
                "RemoteView.Infrastructure: Serilog",
                "RemoteView.Infrastructure: Serilog.Extensions.Logging",
                "RemoteView.Infrastructure: Serilog.Sinks.File",
                "RemoteView.Infrastructure: System.Security.Cryptography.ProtectedData",
                "RemoteView.Rdp: Microsoft.Extensions.Logging.Abstractions",
            ],
            packages);
    }

    /// <summary>
    /// VP-01 "상태마다 아이콘·문구가 다르다" (DESIGN-SYSTEM §1-3, §3.2: color and shape together): in the settings' rows and on the
    /// device modal's cause screen every state has an icon and a color of its own — one is the style's plain look, each
    /// other one a trigger. (The texts: <see cref="RemoteAccessSettingsViewModelTests"/>, <see cref="TailscaleDevicesViewModelTests"/>.)
    /// </summary>
    [Theory]
    [InlineData("RemoteAccessSettingsView.xaml", "RowStateIcon", RemoteAccessRowState.Ok)]
    [InlineData("TailscaleDevicesView.xaml", "ProblemIcon", RemoteAccessRowState.Attention)]
    public void StateIcons_DifferInShapeAndColor(string view, string styleKey, RemoteAccessRowState plain)
    {
        var style = SourceTree.Xaml("src", "RemoteView.App", "Views", "Modals", view).Descendants(SourceTree.Presentation + "Style")
            .Single(element => (string?)element.Attribute(SourceTree.X + "Key") == styleKey);
        var looks = new Dictionary<string, (string? Symbol, string? Color)> { [plain.ToString()] = Look(style) };
        foreach (var trigger in style.Descendants(SourceTree.Presentation + "DataTrigger"))
        {
            looks.Add(((string)trigger.Attribute("Value")!).Replace("{x:Static vm:RemoteAccessRowState.", string.Empty, StringComparison.Ordinal).TrimEnd('}'), Look(trigger));
        }

        // The cause screen never says "ok": there would be a list then.
        var states = Enum.GetNames<RemoteAccessRowState>().Where(name => plain == RemoteAccessRowState.Ok || name != nameof(RemoteAccessRowState.Ok));
        Assert.Equal(states.Order(StringComparer.Ordinal), looks.Keys.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(looks.Values, look => look.Symbol is null || look.Color is null);
        Assert.Equal(looks.Count, looks.Values.Select(look => look.Symbol).Distinct().Count());
        Assert.Equal(looks.Count, looks.Values.Select(look => look.Color).Distinct().Count());

        static (string?, string?) Look(XElement owner)
        {
            var setters = owner.Elements(SourceTree.Presentation + "Setter").ToDictionary(setter => (string)setter.Attribute("Property")!, setter => (string?)setter.Attribute("Value"), StringComparer.Ordinal);
            return (setters.GetValueOrDefault("Symbol"), setters.GetValueOrDefault("Foreground"));
        }
    }

    /// <summary>"File.cs:line: code" of the app's code lines (no comments) that match.</summary>
    private static List<string> Matches(string rule)
    {
        var matches = new List<string>();
        var files = SourceTree.Files("src", "*.cs").ToList();
        Assert.True(files.Count > 100, $"Only {files.Count} sources were found: src was not read.");
        foreach (var file in files)
        {
            var number = 0;
            foreach (var line in File.ReadLines(file))
            {
                number++;
                var code = line.TrimStart();
                if (!code.StartsWith("//", StringComparison.Ordinal) && Regex.IsMatch(code = code.Split(" // ", 2)[0], rule))
                {
                    matches.Add($"{Path.GetFileName(file)}:{number}: {code}");
                }
            }
        }

        return matches;
    }
}
