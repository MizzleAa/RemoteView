using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using RemoteView.App.Controls;
using RemoteView.App.Views;
using RemoteView.App.Views.Modals;

namespace RemoteView.App.Tests;

/// <summary>
/// Review fix A4 (GR-04): the clipboard is never read while this process owns it — RDP clipboard redirection renders a
/// remote copy only when asked, from the server, which would hold the UI thread — and a read waits until the UI thread
/// has shown what asked for it (Background priority). The log never holds the clipboard's text.
/// </summary>
public sealed class ClipboardTextTests
{
    private const uint ThisProcess = 4242;

    private const string Secret = "https://remotedesktop.google.com/access/session/rv-clipboard-secret-device";

    [Theory]
    [InlineData(ThisProcess, false)] // A remote session's copy, or the app's own: never read.
    [InlineData(1234u, true)] // Another app's.
    [InlineData(0u, true)] // No owner window: nothing to wait for.
    public async Task TryGetText_ReadsOnlyAClipboardOfAnotherProcess(uint owner, bool read)
    {
        var clipboard = new FakeSystemClipboard { Owner = owner, Text = Secret };
        var log = new TestLogger<ClipboardText>();

        var text = await new ClipboardText(log, null, clipboard, ThisProcess).TryGetTextAsync();

        Assert.Equal(read ? Secret : null, text);
        Assert.Equal(read ? 1 : 0, clipboard.Reads);
        if (read)
        {
            Assert.Empty(log.Entries);
        }
        else
        {
            var entry = Assert.Single(log.Entries);
            Assert.Equal(LogLevel.Debug, entry.Level);
            Assert.Equal("The clipboard is owned by this process; not read", entry.Message);
        }
    }

    [Theory]
    [InlineData(0u, 0u, false)]
    [InlineData(0u, 7u, false)]
    [InlineData(7u, 7u, true)]
    [InlineData(7u, 8u, false)]
    public void IsOwnedByThisProcess_OnlyTheSameProcess(uint owner, uint process, bool owned) =>
        Assert.Equal(owned, ClipboardText.IsOwnedByThisProcess(owner, process));

    /// <summary>Another app keeps the clipboard open (or anything else): no text, and the log says only what kind of failure.</summary>
    [Fact]
    public async Task TryGetText_ReadFails_IsNull_AndLogsTheKindOnly()
    {
        var clipboard = new FakeSystemClipboard { Owner = 1234, ReadFailure = new COMException("OpenClipboard failed: " + Secret) };
        var log = new TestLogger<ClipboardText>();

        Assert.Null(await new ClipboardText(log, null, clipboard, ThisProcess).TryGetTextAsync());

        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Contains(nameof(COMException), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("rv-clipboard-secret", entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public void TrySetText_WriteFails_IsFalse_AndLogsTheKindOnly()
    {
        var clipboard = new FakeSystemClipboard { WriteFailure = new COMException("CLIPBRD_E_CANT_OPEN") };
        var log = new TestLogger<ClipboardText>();
        var text = new ClipboardText(log, null, clipboard, ThisProcess);

        Assert.False(text.TrySetText(Secret));

        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.DoesNotContain("rv-clipboard-secret", entry.Message, StringComparison.Ordinal);

        clipboard.WriteFailure = null;
        Assert.True(text.TrySetText("https://www.google.com/chrome/"));
        Assert.Equal(["https://www.google.com/chrome/"], clipboard.Written);
    }

    /// <summary>
    /// With the UI thread's dispatcher the read is queued at Background priority: rendering and input that wait go first
    /// (the modal that asked is on screen and answers), then the clipboard is read and the task completes on that thread.
    /// </summary>
    [Fact]
    public void TryGetText_WithADispatcher_ReadsAfterRenderingAndInput()
    {
        var order = new List<string>();
        string? result = null;
        DispatcherThread.Run(dispatcher =>
        {
            var clipboard = new FakeSystemClipboard { Owner = 1234, Text = Secret, OnRead = () => order.Add("read") };
            var read = new ClipboardText(new TestLogger<ClipboardText>(), dispatcher, clipboard, ThisProcess).TryGetTextAsync();
            order.Add(read.IsCompleted ? "read at once" : "queued");
            dispatcher.BeginInvoke(DispatcherPriority.Render, () => order.Add("render"));
            dispatcher.BeginInvoke(DispatcherPriority.Input, () => order.Add("input"));
            _ = Finish(read, dispatcher);
        });

        Assert.Equal(["queued", "render", "input", "read", "completed on the UI thread"], order);
        Assert.Equal(Secret, result);

        async Task Finish(Task<string?> read, Dispatcher dispatcher)
        {
            result = await read;
            order.Add(dispatcher.CheckAccess() ? "completed on the UI thread" : "completed elsewhere");
            dispatcher.InvokeShutdown();
        }
    }

    private sealed class FakeSystemClipboard : ISystemClipboard
    {
        public uint Owner { get; set; }

        public string? Text { get; set; }

        public Exception? ReadFailure { get; set; }

        public Exception? WriteFailure { get; set; }

        public Action? OnRead { get; set; }

        public int Reads { get; private set; }

        public List<string> Written { get; } = [];

        public uint OwnerProcessId() => Owner;

        public string? ReadText()
        {
            Reads++;
            OnRead?.Invoke();
            return ReadFailure is null ? Text : throw ReadFailure;
        }

        public void WriteText(string text)
        {
            if (WriteFailure is not null)
            {
                throw WriteFailure;
            }

            Written.Add(text);
        }
    }
}

/// <summary>
/// M4 re-review: the close decision of the modal window (Esc, ✕, Alt+F4, the view model) as a pure rule — a confirmed close
/// always closes; otherwise a modal that cannot be closed stays, a clean one closes, a dirty one asks once.
/// </summary>
public sealed class ModalCloseRulesTests
{
    [Theory]
    [InlineData(true, false, true, false, nameof(ModalCloseDecision.Close))] // The view model asked (or the user agreed to discard).
    [InlineData(true, true, true, true, nameof(ModalCloseDecision.Close))]
    [InlineData(false, false, false, false, nameof(ModalCloseDecision.Stay))] // A step that cannot be undone runs (the import's save).
    [InlineData(false, false, true, false, nameof(ModalCloseDecision.Stay))]
    [InlineData(false, true, false, false, nameof(ModalCloseDecision.Close))] // Nothing to lose.
    [InlineData(false, true, false, true, nameof(ModalCloseDecision.Close))]
    [InlineData(false, true, true, false, nameof(ModalCloseDecision.AskToDiscard))] // Unsaved changes: ask first.
    [InlineData(false, true, true, true, nameof(ModalCloseDecision.Stay))] // The question is open already: no second one.
    public void OnClosing_Decides(bool closeConfirmed, bool canClose, bool isDirty, bool isAsking, string expected) =>
        Assert.Equal(expected, ModalCloseRules.OnClosing(closeConfirmed, canClose, isDirty, isAsking).ToString());

    /// <summary>Every combination: a confirmed close closes, nothing else closes a modal that cannot be closed or a dirty one.</summary>
    [Fact]
    public void OnClosing_NeverClosesADirtyOrBusyModalUnlessConfirmed()
    {
        foreach (var confirmed in new[] { false, true })
        {
            foreach (var canClose in new[] { false, true })
            {
                foreach (var dirty in new[] { false, true })
                {
                    foreach (var asking in new[] { false, true })
                    {
                        var decision = ModalCloseRules.OnClosing(confirmed, canClose, dirty, asking);
                        Assert.True(
                            confirmed == (decision == ModalCloseDecision.Close) || (canClose && !dirty && decision == ModalCloseDecision.Close),
                            $"confirmed {confirmed}, canClose {canClose}, dirty {dirty}, asking {asking}: {decision}");
                        Assert.False(decision == ModalCloseDecision.AskToDiscard && (asking || !dirty || !canClose || confirmed));
                    }
                }
            }
        }
    }
}

/// <summary>
/// Review fix 2b n7: a row of choices is one named Group for UI Automation (a StackPanel has no automation peer, so a
/// name on it never reached a screen reader).
/// </summary>
public sealed class ChoiceGroupTests
{
    [Fact]
    public void ChoiceGroup_IsANamedGroup_WhereAStackPanelIsNothing()
    {
        DispatcherThread.Run(dispatcher =>
        {
            var group = new ChoiceGroup();
            AutomationProperties.SetName(group, "브라우저");
            var peer = UIElementAutomationPeer.CreatePeerForElement(group);
            Assert.NotNull(peer);
            Assert.Equal(AutomationControlType.Group, peer.GetAutomationControlType());
            Assert.Equal("브라우저", peer.GetName());

            var panel = new StackPanel();
            AutomationProperties.SetName(panel, "브라우저");
            Assert.Null(UIElementAutomationPeer.CreatePeerForElement(panel));
            dispatcher.InvokeShutdown();
        });
    }
}
