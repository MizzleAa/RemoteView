namespace RemoteView.App.ViewModels.Modals;

/// <summary>An entry of a modal's left navigation (connection editor, settings).</summary>
public sealed record SectionItem<TKey>(TKey Key, string Label, string AutomationId)
    where TKey : struct, Enum;
