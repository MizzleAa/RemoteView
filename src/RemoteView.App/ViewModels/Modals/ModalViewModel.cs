using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>Modal sizes (DESIGN-SYSTEM §3.1): S 440×auto, M 720×640, L 960×640 (only L can be resized).</summary>
public enum ModalSize
{
    Small,
    Medium,
    Large,
}

/// <summary>
/// Base of every modal: title, size, footer buttons and the close protocol. The modal window supplies the header and
/// footer; the body comes from a DataTemplate for the derived type. Closing through Esc, the close button or the
/// secondary button asks first when <see cref="IsDirty"/> is set, and does nothing while <see cref="CanClose"/> is false.
/// </summary>
public abstract partial class ModalViewModel : ValidatableViewModel
{
    [ObservableProperty]
    private string _title = string.Empty;

    /// <summary>Primary (accent, Enter) button text. Null hides the button.</summary>
    [ObservableProperty]
    private string? _primaryText = Strings.Common_OK;

    /// <summary>Secondary button text (closes without the primary action). Null hides the button.</summary>
    [ObservableProperty]
    private string? _secondaryText = Strings.Common_Cancel;

    /// <summary>The primary action is destructive (delete): it is drawn with the Danger color.</summary>
    [ObservableProperty]
    private bool _isPrimaryDanger;

    /// <summary>Optional caption on the left of the footer.</summary>
    [ObservableProperty]
    private string? _footerNote;

    /// <summary>
    /// The footer note reports a finished action (DESIGN-SYSTEM §3.1 "완료 상태": a check icon before it, primary text)
    /// instead of a confirmation modal. The modal turns it off again with its next note.
    /// </summary>
    [ObservableProperty]
    private bool _isFooterNoteSuccess;

    /// <summary>Unsaved changes: closing without the primary action asks for confirmation.</summary>
    [ObservableProperty]
    private bool _isDirty;

    protected ModalViewModel(string automationId, ModalSize size)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(automationId);
        AutomationId = automationId;
        Size = size;
    }

    /// <summary>Raised when the view model wants its window closed (<see cref="Result"/> is set first).</summary>
    public event EventHandler? CloseRequested;

    /// <summary>UI automation id of the window, for example <c>Modal.ConnectionList</c>.</summary>
    public string AutomationId { get; }

    public ModalSize Size { get; }

    /// <summary>True when the modal closed through its primary action.</summary>
    public bool Result { get; private set; }

    /// <summary>
    /// What the secondary button does instead of closing the modal (the components modal's [다시 확인]); null — the
    /// default — closes it. Esc and the header's close button always close.
    /// </summary>
    public virtual ICommand? SecondaryCommand => null;

    /// <summary>Title of the "discard changes?" confirmation.</summary>
    public virtual string DiscardTitle => Strings.Discard_Title;

    /// <summary>Message of the "discard changes?" confirmation.</summary>
    public virtual string DiscardMessage => Strings.Discard_Message;

    /// <summary>
    /// False while the modal must stay open: a step that cannot be undone or stopped runs (the import's save). The close
    /// button is dimmed, Esc does nothing and Alt+F4 is refused; the view model can still close itself
    /// (<see cref="Close"/>). A derived modal raises PropertyChanged for it when it changes.
    /// </summary>
    public virtual bool CanClose => true;

    /// <summary>Called once after the window closed, however it closed. Drop transient secrets here.</summary>
    public virtual void OnClosed()
    {
    }

    /// <summary>Closes the window. <paramref name="result"/> true means the primary action completed.</summary>
    protected void Close(bool result)
    {
        Result = result;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Runs the primary action. The default closes with a positive result.</summary>
    protected virtual Task OnPrimaryAsync()
    {
        Close(true);
        return Task.CompletedTask;
    }

    protected virtual bool CanRunPrimary() => true;

    [RelayCommand(CanExecute = nameof(CanRunPrimary))]
    private Task PrimaryAsync() => OnPrimaryAsync();
}
