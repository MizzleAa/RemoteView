using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using RemoteView.Core.Sessions;

namespace RemoteView.Rdp.Tests;

/// <summary>
/// Runs an async scenario on a new STA thread inside a WinForms message loop (what the RDP ActiveX needs to raise its
/// events). A watchdog ends the loop after the timeout; the window is always closed and disposed.
/// </summary>
internal static class WinFormsLoop
{
    public static void Run(bool showForm, Func<Form, Task> scenario, TimeSpan timeout)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            using var form = new Form
            {
                Text = "RemoteView Rdp smoke",
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(40, 40),
                ClientSize = new Size(800, 600),
            };
            using var context = new ApplicationContext();
            using var watchdog = new System.Windows.Forms.Timer { Interval = (int)timeout.TotalMilliseconds };
            watchdog.Tick += (_, _) =>
            {
                watchdog.Stop();
                failure ??= new TimeoutException($"The scenario did not finish within {timeout.TotalSeconds:0} s.");
                context.ExitThread();
            };

            async Task RunScenarioAsync()
            {
                try
                {
                    await scenario(form);
                }
                catch (Exception ex)
                {
                    failure ??= ex;
                }
                finally
                {
                    watchdog.Stop();
                    context.ExitThread();
                }
            }

            void Start()
            {
                watchdog.Start();
                _ = RunScenarioAsync();
            }

            if (showForm)
            {
                form.Shown += (_, _) => Start();
                form.Show();
            }
            else
            {
                // Never shown: start once the message loop runs. The form exists only as a parent.
                SynchronizationContext.Current!.Post(_ => Start(), null);
            }

            Application.Run(context);

            // Leaving the main loop can already dispose the thread's windows.
            if (!form.IsDisposed)
            {
                form.Close();
            }
        })
        {
            IsBackground = true,
            Name = "RemoteView.Rdp.Tests WinForms",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(timeout + TimeSpan.FromSeconds(30)))
        {
            throw new TimeoutException("The WinForms test thread did not end.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <summary>Completes when <paramref name="condition"/> holds (checked now and after each state change).</summary>
    public static Task WhenAsync(IRdpSession session, Func<IRdpSession, bool> condition)
    {
        if (condition(session))
        {
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnStateChanged(object? sender, EventArgs e)
        {
            if (condition(session))
            {
                session.StateChanged -= OnStateChanged;
                completion.TrySetResult();
            }
        }

        session.StateChanged += OnStateChanged;
        return completion.Task;
    }
}
