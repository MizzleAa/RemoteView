using RemoteView.App.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// LY-01–04 invariants of <see cref="LayoutService"/> over whole preset sequences: no session is ever lost or duplicated,
/// the shown session stays shown, every pane's selection is one of its own sessions, and a preset change moves only what
/// the new number of panes forces (a move reparents the RDP host, the risky operation of LY-04; review fix U4):
/// the same number of panes moves nothing, fewer panes move only the vanished panes' sessions, more panes fill only the
/// new panes, one hidden session each.
/// </summary>
public sealed class LayoutServiceInvariantTests
{
    private static readonly LayoutPreset[] Tour =
    [
        LayoutPreset.Columns2, LayoutPreset.Grid2x2, LayoutPreset.Rows2, LayoutPreset.OnePlusTwo, LayoutPreset.Tabs,
        LayoutPreset.Grid2x2, LayoutPreset.OnePlusTwo, LayoutPreset.Columns2, LayoutPreset.Rows2, LayoutPreset.Tabs,
    ];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(9)]
    public void ApplyPreset_AnySequence_KeepsEverySessionExactlyOnce_AndTheShownSessionShown(int sessionCount)
    {
        var sessions = Sessions(sessionCount);
        var layout = WithSessions(sessions);
        var shown = layout.ActiveSessionId;

        foreach (var preset in Tour)
        {
            layout.ApplyPreset(preset);

            Assert.Equal(preset, layout.Preset);
            Assert.Equal(LayoutService.PaneCount(preset), layout.Panes.Count);
            Assert.Equal(sessions.Order(), layout.Panes.SelectMany(pane => pane.SessionIds).Order());
            Assert.Equal(shown, layout.ActiveSessionId);
            Assert.Contains(layout.ActivePaneId, layout.Panes.Select(pane => pane.Id));
            Assert.All(layout.Panes, pane =>
            {
                Assert.Equal(pane.SessionIds.Count == 0, pane.ActiveSessionId is null);
                Assert.True(pane.ActiveSessionId is not Guid id || pane.SessionIds.Contains(id));
            });
        }
    }

    [Theory]
    [InlineData(LayoutPreset.Columns2, LayoutPreset.Rows2)]
    [InlineData(LayoutPreset.Rows2, LayoutPreset.Columns2)]
    public void ApplyPreset_SamePaneCountWithEveryPaneShowingASession_MovesNoSession(LayoutPreset from, LayoutPreset to)
    {
        var layout = WithSessions(Sessions(4));
        layout.ApplyPreset(from);
        var before = Snapshot(layout);

        layout.ApplyPreset(to);

        Assert.Equal(to, layout.Preset);
        Assert.Equal(before, Snapshot(layout));
    }

    /// <summary>
    /// Random tab moves, pane and tab activations and preset changes (seeded, so every run is the same): after each preset
    /// change only the sessions the new pane count forces have moved.
    /// </summary>
    [Theory]
    [InlineData(1, 3)]
    [InlineData(2, 5)]
    [InlineData(3, 6)]
    [InlineData(4, 9)]
    [InlineData(5, 2)]
    public void ApplyPreset_AfterAnyMovesAndActivations_MovesOnlyWhatThePaneCountForces(int seed, int sessionCount)
    {
        var random = new Random(seed);
        var sessions = Sessions(sessionCount);
        var layout = WithSessions(sessions);
        var presets = Enum.GetValues<LayoutPreset>();
        var applied = 0;

        for (var step = 0; step < 400; step++)
        {
            switch (random.Next(5))
            {
                case 0:
                case 1:
                    ApplyAndCheckMinimalMoves(layout, presets[random.Next(presets.Length)]);
                    applied++;
                    break;
                case 2:
                    var pane = layout.Panes[random.Next(layout.Panes.Count)];
                    layout.MoveSession(sessions[random.Next(sessions.Count)], pane.Id, random.Next(-1, sessionCount + 2));
                    break;
                case 3:
                    layout.ActivatePane(layout.Panes[random.Next(layout.Panes.Count)].Id);
                    break;
                default:
                    layout.Activate(sessions[random.Next(sessions.Count)]);
                    break;
            }

            Assert.Equal(sessions.Order(), layout.Panes.SelectMany(pane => pane.SessionIds).Order());
            Assert.All(layout.Panes, pane =>
            {
                Assert.Equal(pane.SessionIds.Count == 0, pane.ActiveSessionId is null);
                Assert.True(pane.ActiveSessionId is not Guid id || pane.SessionIds.Contains(id));
            });
        }

        Assert.True(applied > 50, "The sequence should change presets often.");
    }

    /// <summary>
    /// LY-07: random detaches, moves between windows (main ↔ detached, detached ↔ detached), window closes, merges,
    /// closed and opened sessions, activations, tab switches and presets (seeded, so every run is the same). After every
    /// step: each session is in exactly one pane, no detached window is empty, the main window has the preset's panes, its
    /// active pane is one of them, the active pane exists (and is the main active pane when it is a main pane), and every
    /// pane shows one of its own sessions.
    /// </summary>
    [Theory]
    [InlineData(11, 4)]
    [InlineData(12, 6)]
    [InlineData(13, 9)]
    [InlineData(14, 2)]
    [InlineData(15, 1)]
    public void AnySequenceWithDetachedWindows_KeepsEverySessionInExactlyOnePane(int seed, int sessionCount)
    {
        var random = new Random(seed);
        var next = sessionCount;
        var present = Sessions(sessionCount);
        var layout = WithSessions(present);
        var presets = Enum.GetValues<LayoutPreset>();
        var (detached, closed) = (0, 0);

        Guid Pick() => present[random.Next(present.Count)];

        for (var step = 0; step < 600; step++)
        {
            var panes = layout.AllPanes.ToList();
            switch (random.Next(10))
            {
                case 0:
                case 1:
                    layout.DetachSession(Pick(), new ScreenRect(random.Next(0, 1200), random.Next(0, 700), 800, 600));
                    detached++;
                    break;
                case 2:
                case 3:
                    layout.MoveSession(Pick(), panes[random.Next(panes.Count)].Id, random.Next(-1, present.Count + 2));
                    break;
                case 4:
                    if (layout.FloatingWindows.Count > 0)
                    {
                        layout.CloseFloating(layout.FloatingWindows[random.Next(layout.FloatingWindows.Count)].Id);
                        closed++;
                    }

                    break;
                case 5:
                    layout.ApplyPreset(presets[random.Next(presets.Length)]);
                    break;
                case 6:
                    layout.ActivatePane(panes[random.Next(panes.Count)].Id);
                    break;
                case 7:
                    layout.Activate(Pick());
                    break;
                case 8:
                    if (present.Count > 1 && random.Next(2) == 0)
                    {
                        var gone = Pick();
                        layout.RemoveSession(gone);
                        present.Remove(gone);
                    }
                    else
                    {
                        // At the end of the main active pane, or of any pane (a device a page asked for, GR.md §9.7).
                        var added = new Guid(++next, 0, 0, new byte[8]);
                        layout.AddSession(added, random.Next(2) == 0 ? null : panes[random.Next(panes.Count)].Id);
                        present.Add(added);
                    }

                    break;
                default:
                    if (random.Next(5) == 0)
                    {
                        layout.CloseAllFloating();
                    }
                    else
                    {
                        layout.ActivateNext(panes[random.Next(panes.Count)].Id, random.Next(2) == 0);
                    }

                    break;
            }

            AssertInvariants(layout, present, $"seed {seed}, step {step}");
        }

        Assert.True(detached > 60 && closed > 10, $"The sequence should detach ({detached}) and close windows ({closed}) often.");
    }

    [Fact]
    public void ApplyPreset_FewerPanes_KeepsTheSessionsOfTheRemainingPanesWhereTheyAre()
    {
        var layout = WithSessions(Sessions(4));
        layout.ApplyPreset(LayoutPreset.Grid2x2);
        var first = layout.Panes[0].SessionIds.ToArray();
        var second = layout.Panes[1].SessionIds.ToArray();

        layout.ApplyPreset(LayoutPreset.OnePlusTwo);

        // Only the sessions of the vanished pane move (to the last kept pane); the others stay in their pane.
        Assert.Equal(first, layout.Panes[0].SessionIds);
        Assert.Equal(second, layout.Panes[1].SessionIds);
    }

    [Fact]
    public void ApplyPreset_Tabs_FromAnEmptyActivePane_ShowsTheSessionOfTheKeptPane()
    {
        var (a, b) = (Sessions(2)[0], Sessions(2)[1]);
        var layout = WithSessions([a, b]);
        layout.ApplyPreset(LayoutPreset.Grid2x2); // [b] [a] [] []
        layout.ActivatePane(layout.Panes[3].Id);   // The user clicked an empty pane.
        Assert.Null(layout.ActiveSessionId);

        layout.ApplyPreset(LayoutPreset.Tabs);

        var pane = Assert.Single(layout.Panes);
        Assert.Equal([b, a], pane.SessionIds);
        Assert.Equal(b, layout.ActiveSessionId);
    }

    [Fact]
    public void UnknownIdsAndNoOps_RaiseNoChange()
    {
        var (a, unknown) = (Sessions(2)[0], Sessions(2)[1]);
        var layout = WithSessions([a]);
        var changes = 0;
        layout.Changed += (_, _) => changes++;

        layout.RemoveSession(unknown);
        layout.Activate(unknown);
        layout.ActivatePane(Guid.NewGuid());
        layout.Activate(a);                       // Already shown in the active pane.
        layout.ActivatePane(layout.ActivePaneId); // Already active.

        Assert.Equal(0, changes);
        Assert.False(layout.ActivateNext(forward: true)); // A single tab has no next one.
        Assert.Equal(a, layout.ActiveSessionId);
    }

    [Fact]
    public void ActivateNext_EmptyActivePane_ReturnsFalse()
    {
        var layout = WithSessions(Sessions(3));
        layout.ApplyPreset(LayoutPreset.Grid2x2);
        var empty = layout.Panes.First(pane => pane.SessionIds.Count == 0);
        layout.ActivatePane(empty.Id);

        Assert.False(layout.ActivateNext(forward: true));
        Assert.False(layout.ActivateNext(forward: false));
        Assert.Null(layout.ActiveSessionId);
    }

    private static List<Guid> Sessions(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new Guid(i, 0, 0, new byte[8]))];

    private static LayoutService WithSessions(IEnumerable<Guid> sessions)
    {
        var layout = new LayoutService();
        foreach (var session in sessions)
        {
            layout.AddSession(session);
        }

        return layout;
    }

    /// <summary>The layout invariants with detached windows (ARCHITECTURE §6.2, LY-07).</summary>
    private static void AssertInvariants(LayoutService layout, IReadOnlyCollection<Guid> present, string context)
    {
        var panes = layout.AllPanes.ToList();
        Assert.True(present.Order().SequenceEqual(panes.SelectMany(pane => pane.SessionIds).Order()), $"{context}: every session in exactly one pane.");
        Assert.True(layout.FloatingWindows.All(window => window.Pane.SessionIds.Count > 0), $"{context}: no empty detached window.");
        Assert.Equal(panes.Count, panes.Select(pane => pane.Id).Distinct().Count());
        Assert.Equal(LayoutService.PaneCount(layout.Preset), layout.Panes.Count);
        Assert.True(layout.IsMainPane(layout.MainActivePaneId), $"{context}: the main active pane is a main pane.");
        Assert.Contains(layout.ActivePaneId, panes.Select(pane => pane.Id));
        if (layout.IsMainPane(layout.ActivePaneId))
        {
            Assert.Equal(layout.MainActivePaneId, layout.ActivePaneId);
        }

        Assert.All(panes, pane =>
        {
            Assert.Equal(pane.SessionIds.Count == 0, pane.ActiveSessionId is null);
            Assert.True(pane.ActiveSessionId is not Guid id || pane.SessionIds.Contains(id));
        });
        Assert.All(present, session => Assert.Equal(
            layout.FloatingWindowOf(session) is { } window ? window.Pane.ActiveSessionId : layout.MainActiveSessionId,
            layout.WindowActiveSessionId(session)));
    }

    private static List<(Guid Pane, string Sessions, Guid? Active)> Snapshot(LayoutService layout) =>
        [.. layout.Panes.Select(pane => (pane.Id, string.Join(",", pane.SessionIds), pane.ActiveSessionId))];

    /// <summary>Applies <paramref name="preset"/> and checks the distribution rules of ARCHITECTURE §6.2.</summary>
    private static void ApplyAndCheckMinimalMoves(LayoutService layout, LayoutPreset preset)
    {
        var before = layout.Panes.Select(pane => (pane.Id, Sessions: pane.SessionIds.ToList(), Active: pane.ActiveSessionId)).ToList();
        var shown = layout.ActiveSessionId;
        var count = LayoutService.PaneCount(preset);

        layout.ApplyPreset(preset);

        var after = layout.Panes.Select(pane => (pane.Id, Sessions: pane.SessionIds.ToList(), Active: pane.ActiveSessionId)).ToList();
        var context = $"{string.Join(" | ", before.Select(pane => pane.Sessions.Count))} -> {preset}";
        Assert.Equal(preset, layout.Preset);
        Assert.Equal(count, after.Count);
        Assert.Equal(before.Take(count).Select(pane => pane.Id), after.Take(before.Count).Select(pane => pane.Id));
        if (shown is Guid wasShown)
        {
            Assert.Equal(wasShown, layout.ActiveSessionId);
        }

        if (count == before.Count)
        {
            // Same number of panes: nothing moves, only the shape changes.
            Assert.Equal(before.Select(Describe), after.Select(Describe));
        }
        else if (count < before.Count)
        {
            // Fewer panes: the kept panes keep their tabs; the vanished panes' tabs follow at the end of the last kept one.
            for (var i = 0; i < count - 1; i++)
            {
                Assert.Equal(Describe(before[i]), Describe(after[i]));
            }

            var joined = before[count - 1].Sessions.Concat(before.Skip(count).SelectMany(pane => pane.Sessions));
            Assert.Equal(joined, after[count - 1].Sessions);
        }
        else
        {
            // More panes: every existing pane keeps its shown tab and the order of the rest, and only loses tabs …
            for (var i = 0; i < before.Count; i++)
            {
                Assert.Equal(before[i].Active, after[i].Active);
                Assert.Equal(before[i].Sessions.Where(after[i].Sessions.Contains), after[i].Sessions);
            }

            // … each new pane takes at most one, and a new pane stays empty only when no pane had a hidden tab to give.
            var added = after.Skip(before.Count).ToList();
            Assert.All(added, pane => Assert.True(pane.Sessions.Count <= 1, context));
            if (added.Any(pane => pane.Sessions.Count == 0))
            {
                Assert.All(after, pane => Assert.True(pane.Sessions.Count <= 1, context));
            }

            var moved = before.Sum(pane => pane.Sessions.Count) - after.Take(before.Count).Sum(pane => pane.Sessions.Count);
            Assert.Equal(added.Count(pane => pane.Sessions.Count == 1), moved);
        }
    }

    private static string Describe((Guid Id, List<Guid> Sessions, Guid? Active) pane) =>
        $"{pane.Id}: {string.Join(",", pane.Sessions)} [{pane.Active}]";
}
