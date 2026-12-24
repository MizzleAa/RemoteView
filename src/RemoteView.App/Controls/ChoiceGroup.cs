using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace RemoteView.App.Controls;

/// <summary>
/// A row (or column) of choices — radio buttons — that UI Automation sees as one named group (review fix 2b n7): a plain
/// StackPanel has no automation peer, so an <c>AutomationProperties.Name</c> on it never reaches a screen reader, which
/// then reads the options without saying what they choose. This panel lays out like a StackPanel and is a Group element
/// whose name is <c>AutomationProperties.Name</c> (for example "연결 종류", "브라우저"); its children stay as they are.
/// </summary>
public sealed class ChoiceGroup : StackPanel
{
    protected override AutomationPeer OnCreateAutomationPeer() => new ChoiceGroupAutomationPeer(this);

    private sealed class ChoiceGroupAutomationPeer(ChoiceGroup owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(ChoiceGroup);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
    }
}
