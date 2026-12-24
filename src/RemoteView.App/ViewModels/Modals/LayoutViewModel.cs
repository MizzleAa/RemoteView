using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Sessions;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>One preset tile: number key, label, and whether it is the current layout.</summary>
public sealed record LayoutPresetItem(LayoutPreset Preset, int Number, string Label, string Description, bool IsCurrent)
{
    public string AutomationId => "Modal.Layout.Preset." + Preset;

    public string NumberText => Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// Layout presets (LY-01, S): five tiles with a small diagram, the current one marked. A click or the number keys 1–5
/// apply a preset at once (the panes change under the dimmed window) and close the modal. Presets shape the main window
/// only; while detached windows are open (LY-07) a row merges them all back ("분리된 창 n개 모두 합치기").
/// </summary>
public sealed partial class LayoutViewModel : ModalViewModel
{
    private readonly SessionWorkspace _workspace;

    public LayoutViewModel(SessionWorkspace workspace)
        : base("Modal.Layout", ModalSize.Small)
    {
        _workspace = workspace;
        Title = Strings.Layout_Title;
        PrimaryText = null;
        SecondaryText = Strings.Common_Close;
        FooterNote = Strings.Layout_KeysHint;
        Presets =
        [
            Item(LayoutPreset.Tabs, 1, Strings.Layout_Tabs, Strings.Layout_TabsDescription),
            Item(LayoutPreset.Columns2, 2, Strings.Layout_Columns2, Strings.Layout_Columns2Description),
            Item(LayoutPreset.Rows2, 3, Strings.Layout_Rows2, Strings.Layout_Rows2Description),
            Item(LayoutPreset.OnePlusTwo, 4, Strings.Layout_OnePlusTwo, Strings.Layout_OnePlusTwoDescription),
            Item(LayoutPreset.Grid2x2, 5, Strings.Layout_Grid2x2, Strings.Layout_Grid2x2Description),
        ];
        FloatingCount = workspace.FloatingWindows.Count;
    }

    public IReadOnlyList<LayoutPresetItem> Presets { get; }

    public LayoutPreset Current => _workspace.Preset;

    /// <summary>Detached windows open when the modal opened (LY-07).</summary>
    public int FloatingCount { get; }

    public bool HasFloatingWindows => FloatingCount > 0;

    /// <summary>"분리된 창 2개 모두 합치기".</summary>
    public string MergeAllText => string.Format(CultureInfo.CurrentCulture, Strings.Layout_MergeAll, FloatingCount);

    private LayoutPresetItem Item(LayoutPreset preset, int number, string label, string description) =>
        new(preset, number, label, description, preset == _workspace.Preset);

    [RelayCommand]
    private void Select(LayoutPreset preset)
    {
        _workspace.ApplyPreset(preset);
        Close(true);
    }

    /// <summary>Number keys 1–5.</summary>
    [RelayCommand]
    private void SelectNumber(string? number)
    {
        if (int.TryParse(number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value)
            && Presets.FirstOrDefault(item => item.Number == value) is { } item)
        {
            Select(item.Preset);
        }
    }

    /// <summary>LY-07: every detached window joins the main window (their sessions stay connected), then the modal closes.</summary>
    [RelayCommand(CanExecute = nameof(HasFloatingWindows))]
    private void MergeAll()
    {
        _workspace.MergeAllFloating();
        Close(true);
    }
}
