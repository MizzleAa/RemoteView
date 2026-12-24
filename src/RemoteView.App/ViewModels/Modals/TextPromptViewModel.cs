using CommunityToolkit.Mvvm.ComponentModel;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>Asks for one line of text, for example a folder name (S). Blank input is rejected.</summary>
public sealed partial class TextPromptViewModel : ModalViewModel
{
    private readonly string _requiredMessage;

    [ObservableProperty]
    private string _text;

    public TextPromptViewModel(string automationId, string title, string label, string text, string primaryText, string requiredMessage)
        : base(automationId, ModalSize.Small)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredMessage);
        Title = title;
        Label = label;
        PrimaryText = primaryText;
        _text = text;
        _requiredMessage = requiredMessage;
    }

    public string Label { get; }

    /// <summary>The trimmed text after a positive result.</summary>
    public string Value => Text.Trim();

    protected override Task OnPrimaryAsync()
    {
        if (string.IsNullOrWhiteSpace(Text))
        {
            SetError(nameof(Text), _requiredMessage);
            return Task.CompletedTask;
        }

        Close(true);
        return Task.CompletedTask;
    }

    // One-line prompts are not "dirty": closing them never asks for confirmation.
    partial void OnTextChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            ClearErrors(nameof(Text));
        }
    }
}
