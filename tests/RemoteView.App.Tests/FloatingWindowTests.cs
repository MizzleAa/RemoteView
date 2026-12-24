using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

/// <summary>
/// The detached window's view model (LY-07, DESIGN-SYSTEM §2.5): its title follows the session it shows, the title bar
/// buttons (merge, session actions over this window), and the tab shortcuts acting on this window's own pane.
/// </summary>
public sealed class FloatingWindowViewModelTests
{
    private static (TestApp App, SessionViewModel A, SessionViewModel B, FloatingWindowViewModel Window) WithDetachedB(TestApp? existing = null)
    {
        var app = existing ?? new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var (a, b) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1]);
        app.Sessions.DetachSession(b);
        return (app, a, b, app.Sessions.FloatingWindows[0]);
    }

    [Fact]
    public void Title_FollowsTheShownSession_AndItsRename()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        app.Sessions.Open(app.Quick());
        var web = app.Sessions.Sessions[0];
        app.Sessions.DetachSession(web);
        var window = app.Sessions.FloatingWindows[0];
        Assert.Equal("web-01", window.Title);
        Assert.Equal("web-01 — RemoteView", window.WindowTitle);

        var node = (ConnectionNode)app.Catalog.Find(TestApp.Web01)!;
        app.Catalog.Update(node with { Name = "web-01 (운영)" });
        Assert.Equal("web-01 (운영)", window.Title);

        window.Pane.Drop(app.Sessions.Sessions[1], 1); // The quick connection joins and is shown.
        Assert.Equal("rv-smoke.invalid", window.Title);
        Assert.Equal("rv-smoke.invalid — RemoteView", window.WindowTitle);
    }

    [Fact]
    public async Task SessionActions_OpenOverThisWindow_AndTheChosenActionRunsAfterwardsWithTheSameOwner()
    {
        var (app, _, b, window) = WithDetachedB();
        var rdp = app.Rdp(b);
        rdp.BecomeConnected(app.Time.Now);
        app.Dialogs.Factory = type => type == typeof(SessionActionsViewModel) ? new SessionActionsViewModel(app.Sessions, app.CatalogService) : null;
        string[]? callsWhileOpen = null;
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            if (viewModel is not SessionActionsViewModel actions)
            {
                return false;
            }

            Assert.Same(b, actions.Session);
            Assert.True(actions.IsDetached);
            actions.SendCtrlAltDelCommand.Execute(null);
            callsWhileOpen = [.. rdp.Calls];
            return actions.Result;
        };

        await window.OpenSessionActionsCommand.ExecuteAsync(null);

        Assert.Equal((typeof(SessionActionsViewModel), window.Owner), Assert.Single(app.Dialogs.Owners));
        Assert.Empty(callsWhileOpen!);
        Assert.Equal(["SendCtrlAltDel"], rdp.Calls);
    }

    [Fact]
    public async Task SessionActions_SaveChosenInTheWindow_OpensTheEditorOverTheWindow()
    {
        var (app, _, _, window) = WithDetachedB();
        app.Dialogs.Factory = type => type == typeof(SessionActionsViewModel) ? new SessionActionsViewModel(app.Sessions, app.CatalogService) : null;
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            if (viewModel is SessionActionsViewModel actions)
            {
                actions.SaveCommand.Execute(null);
                return actions.Result;
            }

            return false;
        };

        await window.OpenSessionActionsCommand.ExecuteAsync(null);

        Assert.Equal(
            [(typeof(SessionActionsViewModel), window.Owner), (typeof(ViewModels.Modals.Editor.ConnectionEditorViewModel), window.Owner)],
            app.Dialogs.Owners);
    }

    [Fact]
    public async Task TabShortcuts_ActOnThisWindowsPane()
    {
        var app = new TestApp();
        foreach (var host in new[] { "a.invalid", "b.invalid", "c.invalid" })
        {
            app.Sessions.Open(app.Quick(host));
        }

        var (a, b, c) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1], app.Sessions.Sessions[2]);
        app.Sessions.DetachSession(c);
        var window = app.Sessions.FloatingWindows[0];
        Assert.False(window.NextTabCommand.CanExecute(null)); // One tab.
        window.Pane.Drop(b, 1);                              // [c, b], b shown; the main window keeps a.
        Assert.True(window.NextTabCommand.CanExecute(null));

        window.NextTabCommand.Execute(null);
        Assert.Same(c, window.Session);
        Assert.Same(c, app.Sessions.ActiveSession);
        window.PreviousTabCommand.Execute(null);
        Assert.Same(b, window.Session);
        Assert.Same(a, app.Sessions.MainActiveSession);

        await window.CloseTabCommand.ExecuteAsync(null); // Ctrl+W in the window: its shown tab.
        Assert.Equal([a, c], app.Sessions.Sessions);
        Assert.Same(c, window.Session);
    }

    [Fact]
    public void ToggleFullScreen_OnlyForAConnectedSessionOfTheWindow()
    {
        var (app, a, b, window) = WithDetachedB();
        var rdp = app.Rdp(b);
        Assert.False(window.ToggleFullScreenCommand.CanExecute(null));

        rdp.BecomeConnected(app.Time.Now);
        Assert.True(window.ToggleFullScreenCommand.CanExecute(null));
        window.ToggleFullScreenCommand.Execute(null);

        Assert.Equal(["SetFullScreen(True)"], rdp.Calls);
        Assert.Empty(app.Rdp(a).Calls);
    }

    [Fact]
    public void Commands_AreDisabledOnceTheAppIsClosing()
    {
        var (app, a, b, window) = WithDetachedB();
        app.Rdp(a).CloseResult = new TaskCompletionSource().Task; // a waits for its disconnect: the exit is still running.
        app.Rdp(b).CloseResult = new TaskCompletionSource().Task;
        app.Rdp(b).BecomeConnected(app.Time.Now);
        Assert.True(window.MergeCommand.CanExecute(null));

        _ = app.Sessions.CloseAllAsync();

        Assert.True(window.IsAppShuttingDown);
        Assert.False(window.MergeCommand.CanExecute(null));
        Assert.False(window.OpenSessionActionsCommand.CanExecute(null));
        Assert.False(window.ToggleFullScreenCommand.CanExecute(null));
        Assert.False(window.CloseTabCommand.CanExecute(null));
    }
}

/// <summary>Session actions (SS-07) and the layout modal (LY-01) with detached windows (LY-07).</summary>
public sealed class FloatingWindowModalsTests
{
    [Fact]
    public void SessionActions_Detach_ForAnySession_ExceptTheOnlyTabOfADetachedWindow()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var (a, b) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1]);

        var main = Actions(app, b);
        Assert.True(main.DetachCommand.CanExecute(null));
        Assert.False(main.IsDetached);
        main.DetachCommand.Execute(null);
        Assert.Equal(SessionAction.Detach, main.Chosen);
        Assert.True(main.Result);

        app.Sessions.DetachSession(b);
        var alone = Actions(app, b);
        Assert.True(alone.IsDetached);
        Assert.False(alone.DetachCommand.CanExecute(null)); // It has its own window already.

        app.Sessions.FloatingWindows[0].Pane.Drop(a, 1); // Two tabs in the window: either can go to a new one.
        Assert.True(Actions(app, a).DetachCommand.CanExecute(null));
        Assert.True(Actions(app, b).DetachCommand.CanExecute(null));
    }

    [Fact]
    public void SessionActions_MoveTargets_ForADetachedSession_AreTheMainWindowsPanes()
    {
        var app = new TestApp();
        foreach (var host in new[] { "a.invalid", "b.invalid", "c.invalid" })
        {
            app.Sessions.Open(app.Quick(host));
        }

        var c = app.Sessions.Sessions[2];
        app.Sessions.DetachSession(c);

        var tabs = Actions(app, c);
        var target = Assert.Single(tabs.MoveTargets);
        Assert.Equal(Strings.Pane_MainWindow, target.Label);
        Assert.Equal(app.Sessions.Panes[0].Id, target.PaneId);

        app.Sessions.ApplyPreset(LayoutPreset.Columns2);
        var split = Actions(app, c);
        Assert.Equal([Strings.Pane_Left, Strings.Pane_Right], split.MoveTargets.Select(t => t.Label));

        // Choosing one moves the session back into that pane (its window closes).
        split.MoveToCommand.Execute(split.MoveTargets[1]);
        Assert.Equal(SessionAction.Move, split.Chosen);
        app.Sessions.MoveSession(c, split.ChosenPaneId!.Value);
        Assert.Empty(app.Sessions.FloatingWindows);
        Assert.Contains(c, app.Sessions.Panes[1].Sessions);
    }

    [Fact]
    public void Layout_MergeAll_ShowsTheWindowCount_MergesThemAndCloses()
    {
        var app = new TestApp();
        foreach (var host in new[] { "a.invalid", "b.invalid", "c.invalid" })
        {
            app.Sessions.Open(app.Quick(host));
        }

        app.Sessions.DetachSession(app.Sessions.Sessions[1]);
        app.Sessions.DetachSession(app.Sessions.Sessions[2]);
        var layout = new LayoutViewModel(app.Sessions);
        var closed = false;
        layout.CloseRequested += (_, _) => closed = true;

        Assert.True(layout.HasFloatingWindows);
        Assert.Equal(2, layout.FloatingCount);
        Assert.Equal("분리된 창 2개 모두 합치기", layout.MergeAllText);
        layout.MergeAllCommand.Execute(null);

        Assert.Empty(app.Sessions.FloatingWindows);
        Assert.Equal(3, app.Sessions.Panes[0].Sessions.Count);
        Assert.True(closed);
        Assert.True(layout.Result);
    }

    [Fact]
    public void Layout_WithoutDetachedWindows_HasNoMergeRow()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());

        var layout = new LayoutViewModel(app.Sessions);

        Assert.False(layout.HasFloatingWindows);
        Assert.False(layout.MergeAllCommand.CanExecute(null));
    }

    private static SessionActionsViewModel Actions(TestApp app, SessionViewModel session)
    {
        var actions = new SessionActionsViewModel(app.Sessions, app.CatalogService);
        actions.Initialize(session);
        return actions;
    }
}

/// <summary>
/// The main window with detached windows (LY-07): its title shows its own session, the sidebar's session actions and
/// full screen act on the session activated last (also a detached one) over the main window, and the exit question
/// counts the detached sessions too.
/// </summary>
public sealed class ShellWithFloatingWindowsTests
{
    [Fact]
    public void Title_ShowsTheMainWindowsSession_WhileADetachedSessionIsActive()
    {
        var app = new TestApp();
        var shell = app.CreateShell();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));

        app.Sessions.DetachSession(app.Sessions.Sessions[1]);

        Assert.Equal("RemoteView — a.invalid", shell.Title);
        Assert.Equal("b.invalid", app.Sessions.ActiveSession?.Title);
    }

    [Fact]
    public async Task SidebarSessionActions_ActOnTheDetachedActiveSession_OverTheMainWindow()
    {
        var app = new TestApp();
        var shell = app.CreateShell();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var b = app.Sessions.Sessions[1];
        app.Sessions.DetachSession(b);
        app.Rdp(b).BecomeConnected(app.Time.Now);
        app.Dialogs.Factory = type => type == typeof(SessionActionsViewModel) ? new SessionActionsViewModel(app.Sessions, app.CatalogService) : null;
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            var actions = (SessionActionsViewModel)viewModel!;
            Assert.Same(b, actions.Session);
            actions.FullScreenCommand.Execute(null);
            return actions.Result;
        };

        await shell.OpenSessionActionsCommand.ExecuteAsync(null);

        Assert.Equal((typeof(SessionActionsViewModel), DialogOwner.Main), Assert.Single(app.Dialogs.Owners));
        Assert.Equal(["SetFullScreen(True)"], app.Rdp(b).Calls);
    }

    [Fact]
    public void SidebarFullScreen_ActsOnTheDetachedActiveSession()
    {
        var app = new TestApp();
        var shell = app.CreateShell();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var b = app.Sessions.Sessions[1];
        app.Sessions.DetachSession(b);
        app.Rdp(b).BecomeConnected(app.Time.Now);

        Assert.True(shell.FullScreen.Command.CanExecute(null));
        shell.FullScreen.Command.Execute(null);

        Assert.Equal(["SetFullScreen(True)"], app.Rdp(b).Calls);
    }

    [Fact]
    public async Task ConfirmExit_CountsTheSessionsOfDetachedWindows_AndClosesThemAll()
    {
        var app = new TestApp();
        var shell = app.CreateShell();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        app.Sessions.Open(app.Quick("c.invalid"));
        app.Sessions.DetachSession(app.Sessions.Sessions[1]);
        app.Sessions.DetachSession(app.Sessions.Sessions[2]);

        Assert.True(await shell.ConfirmExitAsync());

        Assert.Equal(("RemoteView 종료", "활성 세션 3개를 닫고 종료할까요?"), Assert.Single(app.Dialogs.Confirms));
        Assert.Empty(app.Sessions.Sessions);
        Assert.Empty(app.Sessions.FloatingWindows);
        Assert.All(app.Factory.Created, rdp => Assert.Equal(["CloseAsync", "Dispose"], rdp.Calls));
    }
}

/// <summary>
/// The detached window's XAML (LY-07): the same tab shortcuts as the main window (Ctrl+W, Ctrl+Tab, Ctrl+Shift+Tab,
/// Ctrl+., F11), and no system backdrop — with Mica the GDI-drawn remote desktop lets the backdrop show through (M0 V1).
/// </summary>
public sealed class FloatingWindowSourceTests
{
    private static readonly string[] SharedCommands =
    [
        "OpenSessionActionsCommand", "ToggleFullScreenCommand", "NextTabCommand", "PreviousTabCommand", "CloseTabCommand",
    ];

    [Fact]
    public void KeyBindings_AreTheMainWindowsForTheSharedCommands()
    {
        var main = Gestures("MainWindow.xaml");
        var floating = Gestures("Sessions", "FloatingSessionWindow.xaml");

        foreach (var command in SharedCommands)
        {
            Assert.Equal(Assert.Contains(command, main), Assert.Contains(command, floating));
        }

        Assert.Equal(SharedCommands.Order(StringComparer.Ordinal), floating.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Window_HasNoSystemBackdrop_AndPaintsTheSolidBackground()
    {
        var document = SourceTree.Xaml("src", "RemoteView.App", "Views", "Sessions", "FloatingSessionWindow.xaml");
        var root = document.Root!;

        Assert.Equal("None", (string?)root.Attribute("WindowBackdropType"));
        Assert.Equal("FloatingWindow", (string?)root.Attribute("AutomationProperties.AutomationId"));
        var grid = root.Element(SourceTree.Presentation + "Grid")!;
        Assert.Equal("{DynamicResource RV.Color.Background}", (string?)grid.Attribute("Background"));
    }

    private static Dictionary<string, string> Gestures(params string[] path)
    {
        var document = SourceTree.Xaml(["src", "RemoteView.App", "Views", .. path]);
        var gestures = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var binding in document.Descendants(SourceTree.Presentation + "KeyBinding"))
        {
            var command = ((string?)binding.Attribute("Command"))?.Replace("{Binding ", string.Empty, StringComparison.Ordinal).TrimEnd('}').Trim();
            if (command is not null)
            {
                gestures[command] = $"{(string?)binding.Attribute("Modifiers")}+{(string?)binding.Attribute("Key")}";
            }
        }

        return gestures;
    }
}
