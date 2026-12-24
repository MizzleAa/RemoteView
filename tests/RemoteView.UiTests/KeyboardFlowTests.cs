using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// M2 exit criterion: add → search → rename → delete with the keyboard only (shortcuts, Tab, Enter, F2, Del, Esc).
/// Real keyboard input: needs an unlocked, idle desktop. Every key is sent only while the app is in the foreground
/// (<see cref="GuardedInput"/>), and only after the expected element has the keyboard focus.
/// </summary>
[Trait("Category", "UI")]
public sealed class KeyboardFlowTests
{
    [Fact]
    public void ConnectionLifecycle_KeyboardOnly_Works()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, ThemeMode.Light);
            using (var app = AppSession.Launch(data))
            {
                app.BringToFront(app.Main);
                app.WaitForForeground(app.Main);

                // Ctrl+N: the name field has the focus; name, Tab, host; Tab goes on to the link on the host's label line and
                // then to the port (DESIGN-SYSTEM §3.3); Enter saves.
                app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_N);
                app.WaitForModal("Modal.ConnectionEditor");
                app.WaitForFocus("Modal.ConnectionEditor.Name");
                app.Type("kb-01");
                app.Press(VirtualKeyShort.TAB);
                app.WaitForFocus("Modal.ConnectionEditor.Host");
                app.Type("kb.contoso.test");
                app.Press(VirtualKeyShort.TAB);
                app.WaitForFocus("Modal.ConnectionEditor.PickTailscaleDevice");
                app.Press(VirtualKeyShort.TAB);
                app.WaitForFocus("Modal.ConnectionEditor.Port");
                app.Press(VirtualKeyShort.RETURN);
                app.WaitForClosed("Modal.ConnectionEditor");
                app.WaitForForeground(app.Main);

                // Ctrl+K: the search box has the focus; ↓ moves into the tree, F2 renames (text preselected).
                app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_K);
                var list = app.WaitForModal("Modal.ConnectionList");
                app.WaitForFocus("Modal.ConnectionList.Search");
                app.Type("kb");
                app.WaitUntil(() => TreeItem(app, list, "kb-01", wait: false)?.Patterns.SelectionItem.Pattern.IsSelected.Value == true, "the search result to be selected");
                app.Press(VirtualKeyShort.DOWN);
                app.WaitUntil(() => TreeItem(app, list, "kb-01", wait: false)?.Properties.HasKeyboardFocus.Value == true, "the row to get the focus");
                app.Press(VirtualKeyShort.F2);
                app.WaitForModal("Modal.Rename");
                app.WaitForFocus("Modal.Prompt.Text");
                app.Type("kb-02");
                app.Press(VirtualKeyShort.RETURN);
                app.WaitForClosed("Modal.Rename");
                Assert.NotNull(TreeItem(app, list, "kb-02"));

                // Del asks first; Enter confirms; Esc closes the list.
                app.WaitForForeground(list);
                app.WaitUntil(() => TreeItem(app, list, "kb-02", wait: false)?.Properties.HasKeyboardFocus.Value == true, "the renamed row to keep the focus");
                app.Press(VirtualKeyShort.DELETE);
                app.WaitForModal("Modal.Confirm");
                app.WaitForFocus("Modal.Primary");
                app.Press(VirtualKeyShort.RETURN);
                app.WaitForClosed("Modal.Confirm");
                app.WaitUntil(() => TreeItem(app, list, "kb-02", wait: false) is null, "the deleted row to disappear");
                app.WaitForForeground(list);
                app.Press(VirtualKeyShort.ESCAPE);
                app.WaitForClosed("Modal.ConnectionList");
            }

            var saved = File.ReadAllText(Path.Combine(data, "connections.json"));
            Assert.DoesNotContain("kb-0", saved, StringComparison.Ordinal);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    private static AutomationElement? TreeItem(AppSession app, Window list, string name, bool wait = true)
    {
        var tree = app.FindIn(list, "Modal.ConnectionList.Tree");
        AutomationElement? Find() => tree.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.TreeItem)));
        return wait ? Retry.WhileNull(Find, AppSession.Timeout).Result : Find();
    }
}
