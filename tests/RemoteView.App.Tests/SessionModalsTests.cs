using RemoteView.App.Resources;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

/// <summary>Layout modal (LY-01): five presets, the current one marked, a click or a number key applies and closes.</summary>
public sealed class LayoutViewModelTests
{
    [Fact]
    public void Presets_AreTheFiveInOrderWithNumbersAndTheCurrentMarked()
    {
        var app = new TestApp();
        app.Sessions.ApplyPreset(LayoutPreset.Rows2);

        var layout = new LayoutViewModel(app.Sessions);

        Assert.Equal(
            [LayoutPreset.Tabs, LayoutPreset.Columns2, LayoutPreset.Rows2, LayoutPreset.OnePlusTwo, LayoutPreset.Grid2x2],
            layout.Presets.Select(item => item.Preset));
        Assert.Equal([1, 2, 3, 4, 5], layout.Presets.Select(item => item.Number));
        Assert.Equal([false, false, true, false, false], layout.Presets.Select(item => item.IsCurrent));
        Assert.Equal("Modal.Layout.Preset.Grid2x2", layout.Presets[4].AutomationId);
        Assert.Null(layout.PrimaryText);
        Assert.Equal(Strings.Common_Close, layout.SecondaryText);
        Assert.Equal(Strings.Layout_KeysHint, layout.FooterNote);
        Assert.Equal(ModalSize.Small, layout.Size);
    }

    [Fact]
    public void Select_AppliesThePresetAndCloses()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var layout = new LayoutViewModel(app.Sessions);
        var closed = false;
        layout.CloseRequested += (_, _) => closed = true;

        layout.SelectCommand.Execute(LayoutPreset.Columns2);

        Assert.Equal(LayoutPreset.Columns2, app.Sessions.Preset);
        Assert.Equal(2, app.Sessions.Panes.Count);
        Assert.True(closed);
        Assert.True(layout.Result);
    }

    [Theory]
    [InlineData("1", LayoutPreset.Tabs)]
    [InlineData("4", LayoutPreset.OnePlusTwo)]
    [InlineData("5", LayoutPreset.Grid2x2)]
    public void NumberKeys_PickThePreset(string key, LayoutPreset expected)
    {
        var app = new TestApp();
        app.Sessions.ApplyPreset(LayoutPreset.Columns2);
        var layout = new LayoutViewModel(app.Sessions);

        layout.SelectNumberCommand.Execute(key);

        Assert.Equal(expected, app.Sessions.Preset);
    }

    [Fact]
    public void NumberKeys_OutOfRange_DoNothing()
    {
        var app = new TestApp();
        var layout = new LayoutViewModel(app.Sessions);

        layout.SelectNumberCommand.Execute("9");

        Assert.Equal(LayoutPreset.Tabs, app.Sessions.Preset);
        Assert.False(layout.Result);
    }
}

/// <summary>Session actions modal (SS-07): info card, available actions per state, move targets, the recorded choice.</summary>
public sealed class SessionActionsViewModelTests
{
    private static SessionActionsViewModel Actions(TestApp app, SessionViewModel session)
    {
        var actions = new SessionActionsViewModel(app.Sessions, app.CatalogService);
        actions.Initialize(session);
        return actions;
    }

    [Fact]
    public void Info_ShowsDashesForWhatIsNotKnownYet()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());

        var actions = Actions(app, app.Sessions.Sessions[0]);

        Assert.Equal("rv-smoke.invalid", actions.Session?.Address);
        Assert.Equal(Strings.SessionInfo_NoValue, actions.UserText);
        Assert.Equal(Strings.SessionInfo_NoValue, actions.ResolutionText);
        Assert.Equal(Strings.SessionInfo_NoValue, actions.ConnectedText);
        Assert.False(actions.IsSaved);
        Assert.Null(actions.PrimaryText);
    }

    [Fact]
    public void Info_ConnectedSession_ShowsResolutionAndConnectedTime()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        var session = app.Sessions.Sessions[0];
        app.Rdp(session).BecomeConnected(app.Time.Now, (2560, 1440));
        app.Time.Now += TimeSpan.FromMinutes(12);

        var actions = Actions(app, session);

        Assert.Equal(@"CONTOSO\admin", actions.UserText);
        Assert.Equal("2560 × 1440", actions.ResolutionText);
        Assert.Equal("12분", actions.ConnectedText);
        Assert.True(actions.IsSaved);
    }

    [Fact]
    public void RemoteActions_NeedAConnectedSession()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];
        var actions = Actions(app, session);

        Assert.False(actions.SendCtrlAltDelCommand.CanExecute(null));
        Assert.False(actions.FullScreenCommand.CanExecute(null));
        Assert.False(actions.DisconnectCommand.CanExecute(null));
        Assert.True(actions.ReconnectCommand.CanExecute(null));
        Assert.True(actions.SaveCommand.CanExecute(null));
        Assert.False(actions.EditCommand.CanExecute(null));
        Assert.True(actions.CloseTabCommand.CanExecute(null));

        // The modal follows the session while it is open.
        app.Rdp(session).BecomeConnected(app.Time.Now);
        Assert.True(actions.SendCtrlAltDelCommand.CanExecute(null));
        Assert.True(actions.FullScreenCommand.CanExecute(null));
        Assert.True(actions.DisconnectCommand.CanExecute(null));
    }

    [Fact]
    public void MoveTargets_AreTheOtherPanesByPosition()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        app.Sessions.ApplyPreset(LayoutPreset.OnePlusTwo);

        var single = Actions(new TestApp().With(out var other), other);
        Assert.False(single.CanMove);

        var actions = Actions(app, app.Sessions.ActiveSession!);
        Assert.True(actions.CanMove);
        Assert.Equal([Strings.Pane_RightTop, Strings.Pane_RightBottom], actions.MoveTargets.Select(target => target.Label));
        Assert.Equal("Modal.SessionActions.MoveTo.2", actions.MoveTargets[1].AutomationId);
    }

    [Fact]
    public void Choosing_RecordsTheActionAndCloses()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        app.Sessions.ApplyPreset(LayoutPreset.Columns2);
        var actions = Actions(app, app.Sessions.Sessions[0]);

        actions.MoveToCommand.Execute(actions.MoveTargets[0]);

        Assert.True(actions.Result);
        Assert.Equal(SessionAction.Move, actions.Chosen);
        Assert.Equal(app.Sessions.Panes[1].Id, actions.ChosenPaneId);
    }

    [Fact]
    public void ReadOnlyCatalog_CannotSaveAQuickConnection()
    {
        var app = new TestApp(loadFailure: new Core.Abstractions.DataStoreException("broken"));
        app.Sessions.Open(app.Quick());

        var actions = Actions(app, app.Sessions.Sessions[0]);

        Assert.False(actions.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void ClosingSession_DisablesEveryAction()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];
        var actions = Actions(app, session);
        app.Rdp(session).CloseResult = new TaskCompletionSource().Task;

        _ = app.Sessions.CloseAsync(session);

        Assert.False(actions.ReconnectCommand.CanExecute(null));
        Assert.False(actions.CloseTabCommand.CanExecute(null));
        Assert.Equal(SessionState.Idle, session.State);
    }
}

internal static class TestAppSessionExtensions
{
    /// <summary>Opens one quick connection and returns its session (for one-line setups).</summary>
    public static TestApp With(this TestApp app, out SessionViewModel session)
    {
        app.Sessions.Open(app.Quick());
        session = app.Sessions.Sessions[0];
        return app;
    }
}
