using System.Collections;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RemoteView.App.ViewModels;

/// <summary>
/// <see cref="ObservableObject"/> with <see cref="INotifyDataErrorInfo"/>: errors are set per property by the derived
/// view model (from Core's ConnectionValidator or its own parsing) and shown under the input by the view.
/// </summary>
public abstract class ValidatableViewModel : ObservableObject, INotifyDataErrorInfo
{
    private readonly Dictionary<string, string[]> _errors = new(StringComparer.Ordinal);

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    public bool HasErrors => _errors.Count > 0;

    public IEnumerable GetErrors(string? propertyName) =>
        propertyName is not null && _errors.TryGetValue(propertyName, out var messages) ? messages : [];

    /// <summary>The first error of a property, or null.</summary>
    public string? GetFirstError(string propertyName) =>
        _errors.TryGetValue(propertyName, out var messages) && messages.Length > 0 ? messages[0] : null;

    /// <summary>Replaces the errors of <paramref name="propertyName"/> (an empty list clears them).</summary>
    protected void SetErrors(string propertyName, IReadOnlyCollection<string> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var changed = messages.Count == 0
            ? _errors.Remove(propertyName)
            : !_errors.TryGetValue(propertyName, out var current) || !current.SequenceEqual(messages);
        if (messages.Count > 0)
        {
            _errors[propertyName] = [.. messages];
        }

        if (changed)
        {
            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
            OnPropertyChanged(nameof(HasErrors));
        }
    }

    protected void SetError(string propertyName, string? message) =>
        SetErrors(propertyName, message is null ? [] : [message]);

    protected void ClearErrors(string propertyName) => SetErrors(propertyName, []);
}
