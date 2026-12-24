using System.Drawing;
using System.Windows.Forms;

namespace RemoteView.UiTests;

/// <summary>
/// A window of the tests beside the app, in place of whatever the person at the PC has there, while a tab is dragged out of
/// RemoteView: right behind the app's window and in front of everything else, so the drag passes over and ends on the app
/// and this window only (<see cref="GuardedInput"/> refuses any other). It accepts the drag like an editor or a browser does —
/// the case that once kept a tab from being detached (2026-12-19, VS Code) — whatever the desk looks like.
/// </summary>
internal sealed class DropCatcher : IDisposable
{
    private readonly Thread _thread;
    private CatcherForm? _form;
    private int _drops;

    /// <param name="app">The window of the app that stays in front of this one.</param>
    /// <param name="area">Where the drag may leave the app (physical pixels).</param>
    public DropCatcher(IntPtr app, Rectangle area)
    {
        using var shown = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            using var form = new CatcherForm(area, () => Interlocked.Increment(ref _drops));
            form.Shown += (_, _) =>
            {
                _ = Native.SetWindowPos(form.Handle, app, area.X, area.Y, area.Width, area.Height, Native.SwpNoActivate); // Right behind the app's window.
                _form = form;
                shown.Set();
            };
            Application.Run(form);
        })
        {
            IsBackground = true,
            Name = "RemoteView.UiTests drop area",
        };
        _thread.SetApartmentState(ApartmentState.STA); // OLE drag and drop.
        _thread.Start();
        Assert.True(shown.Wait(TimeSpan.FromSeconds(10)), "The tests' own drop area did not open.");
    }

    /// <summary>How many drags ended on this window (it accepted each of them).</summary>
    public int Drops => Volatile.Read(ref _drops);

    public void Dispose()
    {
        _form?.BeginInvoke(_form.Close);
        _thread.Join(TimeSpan.FromSeconds(10));
    }

    /// <summary>Never activated, not in the task bar.</summary>
    private sealed class CatcherForm : Form
    {
        private const int NoActivateStyle = 0x08000000;
        private const int ToolWindowStyle = 0x00000080;
        private readonly Action _dropped;

        public CatcherForm(Rectangle area, Action dropped)
        {
            _dropped = dropped;
            Text = "RemoteView UI tests: drop area";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            Bounds = area;
            BackColor = SystemColors.ControlDark;
            AllowDrop = true;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= NoActivateStyle | ToolWindowStyle;
                return parameters;
            }
        }

        // The data is never read: it is the app's own object and means nothing outside its process.
        protected override void OnDragEnter(DragEventArgs e) => e.Effect = DragDropEffects.Move;

        protected override void OnDragDrop(DragEventArgs e) => _dropped();
    }
}
