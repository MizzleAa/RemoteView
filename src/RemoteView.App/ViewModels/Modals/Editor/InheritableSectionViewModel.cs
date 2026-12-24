using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RemoteView.Core.Model;

namespace RemoteView.App.ViewModels.Modals.Editor;

/// <summary>
/// A settings group of the connection editor with the "상위 설정 사용" switch (DESIGN-SYSTEM §3.3, CM-08):
/// while <see cref="IsInherited"/> is on, the fields show the inherited values read-only with their origin; switching it
/// off starts editing from those values. <see cref="Build"/> returns null (inherit) or the connection's own group.
/// </summary>
public abstract partial class InheritableSectionViewModel<TGroup> : ValidatableViewModel
    where TGroup : class
{
    private static readonly HashSet<string> NonEditProperties =
    [
        nameof(IsInherited), nameof(IsEditable), nameof(OriginCaption), nameof(HasErrors),
    ];

    private TGroup _inherited;
    private int _applying;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditable))]
    private bool _isInherited = true;

    [ObservableProperty]
    private string _originCaption = string.Empty;

    /// <param name="defaults">Initial inherited value; derived constructors initialize their fields to match it.</param>
    protected InheritableSectionViewModel(TGroup defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        _inherited = defaults;
    }

    /// <summary>Raised when the user changes anything in the section (not when values are loaded).</summary>
    public event EventHandler? Edited;

    /// <summary>
    /// Start of the automation ids of the section's controls, for example <c>Modal.ConnectionEditor.Display</c> (the
    /// connection and folder editors share the section views, DESIGN-SYSTEM §7).
    /// </summary>
    public string AutomationPrefix { get; init; } = string.Empty;

    public bool IsEditable => !IsInherited;

    /// <summary>The value the section shows while inherited.</summary>
    public TGroup Inherited => _inherited;

    /// <summary>Loads the connection's own group (null = inherited) and the value it would inherit.</summary>
    public void Load(TGroup? own, TGroup inherited, SettingOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(inherited);
        _inherited = inherited;
        OriginCaption = Caption(origin);
        Applying(() =>
        {
            IsInherited = own is null;
            Apply(own ?? inherited);
        });
    }

    /// <summary>Updates the inherited value (for example after the folder changed).</summary>
    public void SetInherited(TGroup inherited, SettingOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(inherited);
        _inherited = inherited;
        OriginCaption = Caption(origin);
        if (IsInherited)
        {
            Applying(() => Apply(inherited));
        }
    }

    /// <summary>Null while inherited, otherwise the edited group.</summary>
    public TGroup? Build() => IsInherited ? null : Create();

    internal void ReportError(string propertyName, string? message) => SetError(propertyName, message);

    /// <summary>Shows <paramref name="value"/> in the fields.</summary>
    protected abstract void Apply(TGroup value);

    /// <summary>Creates the group from the fields (fields are valid).</summary>
    protected abstract TGroup Create();

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && !NonEditProperties.Contains(name) && _applying == 0)
        {
            Edited?.Invoke(this, EventArgs.Empty);
        }
    }

    partial void OnIsInheritedChanged(bool value)
    {
        if (value)
        {
            // Back to inheriting: show the inherited values again (and drop field errors with them).
            Applying(() => Apply(_inherited));
        }

        if (_applying == 0)
        {
            Edited?.Invoke(this, EventArgs.Empty);
        }
    }

    private static string Caption(SettingOrigin origin) => EditorText.Origin(origin);

    private void Applying(Action action)
    {
        _applying++;
        try
        {
            action();
        }
        finally
        {
            _applying--;
        }
    }
}
