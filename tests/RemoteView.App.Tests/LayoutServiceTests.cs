using RemoteView.App.Sessions;

namespace RemoteView.App.Tests;

/// <summary>LayoutService: presets and distribution (ARCHITECTURE §6.2), moves, removal, activation.</summary>
public sealed class LayoutServiceTests
{
    private static readonly Guid A = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = new("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = new("00000000-0000-0000-0000-00000000000c");
    private static readonly Guid D = new("00000000-0000-0000-0000-00000000000d");

    private static LayoutService WithSessions(params Guid[] sessions)
    {
        var layout = new LayoutService();
        foreach (var session in sessions)
        {
            layout.AddSession(session);
        }

        return layout;
    }

    private static Guid[][] Tabs(LayoutService layout) => [.. layout.Panes.Select(pane => pane.SessionIds.ToArray())];

    [Fact]
    public void New_HasOneEmptyTabPane()
    {
        var layout = new LayoutService();

        Assert.Equal(LayoutPreset.Tabs, layout.Preset);
        var pane = Assert.Single(layout.Panes);
        Assert.Empty(pane.SessionIds);
        Assert.Equal(pane.Id, layout.ActivePaneId);
        Assert.Null(layout.ActiveSessionId);
    }

    [Theory]
    [InlineData(LayoutPreset.Tabs, 1)]
    [InlineData(LayoutPreset.Columns2, 2)]
    [InlineData(LayoutPreset.Rows2, 2)]
    [InlineData(LayoutPreset.OnePlusTwo, 3)]
    [InlineData(LayoutPreset.Grid2x2, 4)]
    public void PaneCount_PerPreset(LayoutPreset preset, int count)
    {
        var layout = new LayoutService();

        layout.ApplyPreset(preset);

        Assert.Equal(count, LayoutService.PaneCount(preset));
        Assert.Equal(count, layout.Panes.Count);
        Assert.Equal(preset, layout.Preset);
    }

    [Fact]
    public void AddSession_GoesToTheEndOfTheActivePaneAndIsShown()
    {
        var changes = 0;
        var layout = new LayoutService();
        layout.Changed += (_, _) => changes++;

        layout.AddSession(A);
        layout.AddSession(B);

        Assert.Equal([[A, B]], Tabs(layout));
        Assert.Equal(B, layout.ActiveSessionId);
        Assert.Equal(2, changes);
        Assert.Throws<InvalidOperationException>(() => layout.AddSession(A));
    }

    [Fact]
    public void RemoveSession_ShowsTheNextTabOrThePreviousOne()
    {
        var layout = WithSessions(A, B, C);
        layout.Activate(B);

        layout.RemoveSession(B);
        Assert.Equal(C, layout.ActiveSessionId);

        layout.RemoveSession(C);
        Assert.Equal(A, layout.ActiveSessionId);

        layout.RemoveSession(A);
        Assert.Null(layout.ActiveSessionId);
        Assert.Single(layout.Panes);
    }

    [Fact]
    public void RemoveSession_LastOfTheActivePane_ActivatesAPaneThatStillShowsOne()
    {
        var layout = WithSessions(A, B);
        layout.ApplyPreset(LayoutPreset.Columns2);
        var right = layout.Panes[1];
        layout.Activate(right.SessionIds[0]);

        layout.RemoveSession(right.SessionIds[0]);

        Assert.Equal(2, layout.Panes.Count);
        Assert.Empty(layout.Panes[1].SessionIds);
        Assert.Equal(layout.Panes[0].Id, layout.ActivePaneId);
        Assert.NotNull(layout.ActiveSessionId);
    }

    [Fact]
    public void ApplyPreset_MorePanes_EmptyPanesTakeTheLastInactiveSessionOfTheFullestPane()
    {
        var layout = WithSessions(A, B, C);

        layout.ApplyPreset(LayoutPreset.Columns2);

        Assert.Equal([[A, C], [B]], Tabs(layout));
        Assert.Equal(C, layout.ActiveSessionId);
        Assert.Equal(layout.Panes[0].Id, layout.ActivePaneId);
        Assert.Equal(B, layout.Panes[1].ActiveSessionId);
    }

    [Fact]
    public void ApplyPreset_MorePanesThanSessions_LeavesPanesEmpty()
    {
        var layout = WithSessions(A, B);

        layout.ApplyPreset(LayoutPreset.Grid2x2);

        Assert.Equal([[B], [A], [], []], Tabs(layout));
        Assert.Equal(B, layout.ActiveSessionId);
    }

    [Fact]
    public void ApplyPreset_Tabs_MergesEveryPaneInOrderAndKeepsTheActiveSession()
    {
        var layout = WithSessions(A, B, C, D);
        layout.ApplyPreset(LayoutPreset.Grid2x2);
        var active = layout.Panes[2].SessionIds[0];
        layout.Activate(active);

        layout.ApplyPreset(LayoutPreset.Tabs);

        var pane = Assert.Single(layout.Panes);
        Assert.Equal([D, C, B, A], pane.SessionIds);
        Assert.Equal(active, layout.ActiveSessionId);
    }

    [Fact]
    public void ApplyPreset_FewerPanes_OverflowJoinsTheLastKeptPane()
    {
        var layout = WithSessionsInGrid();
        Assert.Equal([[D], [C], [B], [A]], Tabs(layout));

        layout.ApplyPreset(LayoutPreset.Columns2);

        Assert.Equal([[D], [C, B, A]], Tabs(layout));
    }

    [Fact]
    public void ApplyPreset_ActivePaneDisappears_ItsSessionStaysActiveInTheKeptPane()
    {
        var layout = WithSessionsInGrid();
        var active = layout.Panes[3].SessionIds[0];
        layout.Activate(active);

        layout.ApplyPreset(LayoutPreset.Rows2);

        Assert.Equal(active, layout.ActiveSessionId);
        Assert.Equal(layout.Panes[1].Id, layout.ActivePaneId);
        Assert.Contains(active, layout.Panes[1].SessionIds);
    }

    [Fact]
    public void ApplyPreset_SamePaneCount_MovesNothing_EvenWithAnEmptyPane()
    {
        // Review case U4: A, B, C → 좌우 ([A, C] [B]) → B dragged to the end of the left pane → [A, C, B] [].
        var layout = WithSessions(A, B, C);
        layout.ApplyPreset(LayoutPreset.Columns2);
        Assert.Equal([[A, C], [B]], Tabs(layout));
        layout.MoveSession(B, layout.Panes[0].Id, 99);
        Assert.Equal([[A, C, B], []], Tabs(layout));
        var paneIds = layout.Panes.Select(pane => pane.Id).ToList();

        layout.ApplyPreset(LayoutPreset.Rows2);

        // Only the shape changes: C is not moved into the empty pane (that would reparent its RDP window).
        Assert.Equal([[A, C, B], []], Tabs(layout));
        Assert.Equal(paneIds, layout.Panes.Select(pane => pane.Id));
        Assert.Equal(B, layout.ActiveSessionId);
        Assert.Equal(layout.Panes[0].Id, layout.ActivePaneId);
        Assert.Null(layout.Panes[1].ActiveSessionId);
    }

    [Fact]
    public void ApplyPreset_FewerPanes_MovesOnlyTheSessionsOfTheVanishedPanes()
    {
        var layout = WithSessionsInGrid();             // [D] [C] [B] [A]
        layout.MoveSession(C, layout.Panes[0].Id, 99); // [D, C] [] [B] [A]
        layout.MoveSession(A, layout.Panes[2].Id, 99); // [D, C] [] [B, A] []

        layout.ApplyPreset(LayoutPreset.OnePlusTwo);

        // The vanished pane was empty: nothing moves, and the kept empty pane is not refilled.
        Assert.Equal([[D, C], [], [B, A]], Tabs(layout));
        Assert.Equal(A, layout.ActiveSessionId);

        layout.ApplyPreset(LayoutPreset.Columns2);

        // Now the third pane vanishes: only its sessions move, to the end of the last kept pane.
        Assert.Equal([[D, C], [B, A]], Tabs(layout));
        Assert.Equal(A, layout.ActiveSessionId);
        Assert.Equal(layout.Panes[1].Id, layout.ActivePaneId);
    }

    [Fact]
    public void ApplyPreset_MorePanes_FillsOnlyTheNewPanes_AndLeavesTheShownSessionsWhereTheyAre()
    {
        var layout = WithSessions(A, B, C, D);        // [A, B, C, D], D shown
        layout.ApplyPreset(LayoutPreset.Columns2);    // [A, B, D] [C]
        Assert.Equal([[A, B, D], [C]], Tabs(layout));
        layout.MoveSession(C, layout.Panes[0].Id, 1); // [A, C, B, D] [] — C shown in the left pane

        layout.ApplyPreset(LayoutPreset.Grid2x2);

        // The emptied pane stays empty; each new pane takes the last hidden session of the fullest pane; C stays shown.
        Assert.Equal([[A, C], [], [D], [B]], Tabs(layout));
        Assert.Equal(C, layout.ActiveSessionId);
        Assert.Equal(layout.Panes[0].Id, layout.ActivePaneId);
        Assert.Equal(new Guid?[] { C, null, D, B }, layout.Panes.Select(pane => pane.ActiveSessionId));
    }

    [Fact]
    public void ApplyPreset_KeepsPaneIdsOfTheRemainingPanes()
    {
        var layout = WithSessions(A, B, C);
        layout.ApplyPreset(LayoutPreset.Grid2x2);
        var ids = layout.Panes.Select(pane => pane.Id).ToList();

        layout.ApplyPreset(LayoutPreset.OnePlusTwo);

        Assert.Equal(ids.Take(3), layout.Panes.Select(pane => pane.Id));
    }

    [Fact]
    public void MoveSession_ToAnotherPane_InsertsAtTheIndexAndShowsIt()
    {
        var layout = WithSessions(A, B, C);
        layout.ApplyPreset(LayoutPreset.Columns2); // [A, C] [B]
        var right = layout.Panes[1];

        layout.MoveSession(A, right.Id, 0);

        Assert.Equal([[C], [A, B]], Tabs(layout));
        Assert.Equal(A, layout.ActiveSessionId);
        Assert.Equal(right.Id, layout.ActivePaneId);
        Assert.Equal(C, layout.Panes[0].ActiveSessionId);
    }

    [Fact]
    public void MoveSession_WithinAPane_ReordersWithTheIndexAfterRemoval()
    {
        var layout = WithSessions(A, B, C, D);
        var pane = layout.Panes[0].Id;

        layout.MoveSession(A, pane, 2);
        Assert.Equal([[B, C, A, D]], Tabs(layout));

        layout.MoveSession(D, pane, 0);
        Assert.Equal([[D, B, C, A]], Tabs(layout));

        layout.MoveSession(B, pane, 99);
        Assert.Equal([[D, C, A, B]], Tabs(layout));
        Assert.Equal(B, layout.ActiveSessionId);
    }

    [Fact]
    public void MoveSession_UnknownSessionOrPane_Throws()
    {
        var layout = WithSessions(A);

        Assert.Throws<KeyNotFoundException>(() => layout.MoveSession(B, layout.Panes[0].Id, 0));
        Assert.Throws<KeyNotFoundException>(() => layout.MoveSession(A, Guid.NewGuid(), 0));
    }

    [Fact]
    public void ActivateNext_WrapsWithinTheActivePane()
    {
        var layout = WithSessions(A, B, C);

        Assert.True(layout.ActivateNext(forward: true));
        Assert.Equal(A, layout.ActiveSessionId);
        Assert.True(layout.ActivateNext(forward: false));
        Assert.Equal(C, layout.ActiveSessionId);

        var single = WithSessions(A);
        Assert.False(single.ActivateNext(forward: true));
    }

    [Fact]
    public void ActivatePane_MakesAnEmptyPaneTheTargetOfNewSessions()
    {
        var layout = WithSessions(A);
        layout.ApplyPreset(LayoutPreset.Columns2);

        layout.ActivatePane(layout.Panes[1].Id);
        layout.AddSession(B);

        Assert.Equal([[A], [B]], Tabs(layout));
        Assert.Equal(B, layout.ActiveSessionId);
    }

    [Fact]
    public void ReplaceSession_KeepsPositionAndActivation()
    {
        var layout = WithSessions(A, B, C);
        layout.Activate(B);

        layout.ReplaceSession(B, D);

        Assert.Equal([[A, D, C]], Tabs(layout));
        Assert.Equal(D, layout.ActiveSessionId);
        Assert.Throws<KeyNotFoundException>(() => layout.ReplaceSession(B, Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => layout.ReplaceSession(A, C));
    }

    /// <summary>Four sessions spread over a 2×2 grid: [D] [C] [B] [A] by the distribution rule.</summary>
    private static LayoutService WithSessionsInGrid()
    {
        var layout = WithSessions(A, B, C, D);
        layout.ApplyPreset(LayoutPreset.Grid2x2);
        return layout;
    }
}
