namespace RemoteView.App.Views.Modals;

/// <summary>What a modal window does when something asks it to close (Esc, ✕, Alt+F4, the system menu, the view model).</summary>
internal enum ModalCloseDecision
{
    /// <summary>It closes.</summary>
    Close,

    /// <summary>It stays open and nothing more happens.</summary>
    Stay,

    /// <summary>It stays open for now and asks whether to discard the unsaved changes (then closes on yes).</summary>
    AskToDiscard,
}

/// <summary>
/// The close decision of <see cref="ModalWindow"/> (DESIGN-SYSTEM §3.1, review fix of the M4 re-review), kept pure so it
/// is unit tested without a window. The close button and Esc are dimmed or ignored while the view model cannot be closed
/// (<c>CanClose</c>, the same input).
/// </summary>
internal static class ModalCloseRules
{
    /// <param name="closeConfirmed">The view model asked to close (its result is set), or the user agreed to discard already.</param>
    /// <param name="canClose">
    /// The view model can be closed now — false while a step that cannot be undone runs (the import's save): then the modal
    /// stays, so it never looks cancelled while the work goes on.
    /// </param>
    /// <param name="isDirty">There are unsaved changes.</param>
    /// <param name="isAsking">The discard question is open already (a second request does not ask again).</param>
    public static ModalCloseDecision OnClosing(bool closeConfirmed, bool canClose, bool isDirty, bool isAsking) =>
        closeConfirmed ? ModalCloseDecision.Close
        : !canClose ? ModalCloseDecision.Stay
        : !isDirty ? ModalCloseDecision.Close
        : isAsking ? ModalCloseDecision.Stay
        : ModalCloseDecision.AskToDiscard;
}
