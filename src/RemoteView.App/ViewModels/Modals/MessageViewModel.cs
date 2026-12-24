using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;

namespace RemoteView.App.ViewModels.Modals;

public enum MessageKind
{
    Confirm,
    Error,
    Info,
}

/// <summary>Confirmation, error and information modal (S).</summary>
public sealed class MessageViewModel : ModalViewModel
{
    private ICommand? _secondaryCommand;

    private MessageViewModel(MessageKind kind, string automationId, string title, string message, string? detail)
        : base(automationId, ModalSize.Small)
    {
        Kind = kind;
        Title = title;
        Message = message;
        Detail = string.IsNullOrWhiteSpace(detail) ? null : detail;
    }

    public MessageKind Kind { get; }

    public string Message { get; }

    public string? Detail { get; }

    /// <summary>[주소 복사] of <see cref="ErrorWithCopy"/> (keeps the modal open); null for every other message.</summary>
    public override ICommand? SecondaryCommand => _secondaryCommand;

    public static MessageViewModel Confirm(string title, string message, string confirmText, bool isDanger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(confirmText);
        return new MessageViewModel(MessageKind.Confirm, "Modal.Confirm", title, message, null)
        {
            PrimaryText = confirmText,
            SecondaryText = Strings.Common_Cancel,
            IsPrimaryDanger = isDanger,
        };
    }

    public static MessageViewModel Error(string title, string message, string? detail) =>
        new(MessageKind.Error, "Modal.Error", title, message, detail)
        {
            PrimaryText = Strings.Common_OK,
            SecondaryText = null,
        };

    /// <summary>
    /// An error whose detail is an address the user needs elsewhere — a page the default browser did not open (GR-06):
    /// the detail shows it, and [주소 복사] (the secondary button; the modal stays open) puts it on the clipboard. The
    /// footer then says whether that worked (DESIGN-SYSTEM §3.1 '완료 상태').
    /// </summary>
    public static MessageViewModel ErrorWithCopy(string title, string message, string address, IClipboardText clipboard)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentNullException.ThrowIfNull(clipboard);
        var error = new MessageViewModel(MessageKind.Error, "Modal.Error", title, message, address)
        {
            PrimaryText = Strings.Common_OK,
            SecondaryText = Strings.Common_CopyAddress,
        };
        error._secondaryCommand = new RelayCommand(() => error.ShowCopied(clipboard.TrySetText(address)));
        return error;
    }

    public static MessageViewModel Info(string title, string message) =>
        new(MessageKind.Info, "Modal.Info", title, message, null)
        {
            PrimaryText = Strings.Common_OK,
            SecondaryText = null,
        };

    private void ShowCopied(bool copied)
    {
        FooterNote = copied ? Strings.Message_AddressCopied : Strings.Message_CopyFailed;
        IsFooterNoteSuccess = copied;
    }
}
