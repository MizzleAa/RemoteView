using System.Windows.Forms;

namespace RemoteView.Rdp;

/// <summary>Runs work on the UI thread that owns a session.</summary>
internal interface IUiDispatcher
{
    /// <summary>True on the owning UI thread.</summary>
    bool CheckAccess();

    /// <summary>Queues <paramref name="action"/> to run later on the UI thread (never inline).</summary>
    void Post(Action action);
}

/// <summary>
/// <see cref="IUiDispatcher"/> for a WinForms control: <see cref="Control.BeginInvoke(Delegate)"/> once the control has
/// a handle, otherwise the UI thread's <see cref="SynchronizationContext"/> captured at construction (WPF's dispatcher
/// context in the App, the WinForms context in tests).
/// </summary>
internal sealed class ControlUiDispatcher : IUiDispatcher
{
    private readonly Control _control;
    private readonly int _threadId;
    private readonly SynchronizationContext? _context;

    /// <summary>Create on the UI thread, after <paramref name="control"/> was constructed.</summary>
    public ControlUiDispatcher(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        _control = control;
        _threadId = Environment.CurrentManagedThreadId;
        _context = SynchronizationContext.Current;
    }

    public bool CheckAccess() => Environment.CurrentManagedThreadId == _threadId;

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_control.IsHandleCreated && !_control.IsDisposed)
        {
            try
            {
                _control.BeginInvoke(action);
                return;
            }
            catch (InvalidOperationException)
            {
                // The handle was destroyed in between: fall back to the synchronization context.
            }
        }

        if (_context is null)
        {
            throw new InvalidOperationException("The session's UI thread has no message loop to post to.");
        }

        _context.Post(static state => ((Action)state!).Invoke(), action);
    }
}
