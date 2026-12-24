using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RemoteView.App.Services;
using RemoteView.Infrastructure;

namespace RemoteView.App.Tests;

/// <summary>A dedicated STA thread with a WPF dispatcher of its own, for the tests that need one (never the test's thread).</summary>
internal static class DispatcherThread
{
    /// <summary>
    /// Runs <paramref name="body"/> as the dispatcher's first operation (Send priority, like the app's startup code) and
    /// pumps until the dispatcher shuts down — <paramref name="body"/> or a later operation calls InvokeShutdown. A failure
    /// on that thread ends it and is rethrown here.
    /// </summary>
    public static void Run(Action<Dispatcher> body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.UnhandledException += (_, e) =>
            {
                failure ??= e.Exception;
                e.Handled = true;
                dispatcher.InvokeShutdown();
            };
            dispatcher.BeginInvoke(DispatcherPriority.Send, () => body(dispatcher));
            Dispatcher.Run();
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(20)))
        {
            throw new TimeoutException("The dispatcher thread did not finish.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <summary>Runs <paramref name="body"/> on a new thread that has no dispatcher (and no synchronization context).</summary>
    public static void RunWithoutDispatcher(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        {
            IsBackground = true,
        };
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(20)))
        {
            throw new TimeoutException("The thread did not finish.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}

/// <summary>
/// Review fix A3: the app has one UI thread context, made by the composition root on the UI thread at Normal priority —
/// not the startup code's Send, which runs ahead of every waiting operation. Work posted from timers (batch connect turns,
/// browser window checks) queues with the app's other Normal work, first in first out; WPF ranks Send &gt; Normal &gt;
/// DataBind &gt; Render &gt; Input, so it still runs ahead of rendering and input that wait. Without a dispatcher there
/// is none, and that is said once.
/// </summary>
public sealed class UiThreadContextTests
{
    [Fact]
    public void CreateUiContext_PostsAtNormalPriority_EvenFromSendPriorityStartupCode()
    {
        var order = new List<string>();
        DispatcherThread.Run(dispatcher =>
        {
            // Inside a Send priority operation, like App.OnStartup.
            var context = Assert.IsType<DispatcherSynchronizationContext>(AppServices.CreateUiContext(dispatcher, new TestLogger<UiThreadContext>()).Context);
            dispatcher.BeginInvoke(DispatcherPriority.Input, () => order.Add("input"));
            context.Post(_ => order.Add("posted"), null);
            dispatcher.BeginInvoke(DispatcherPriority.Send, () => order.Add("send"));
            dispatcher.BeginInvoke(DispatcherPriority.Background, dispatcher.InvokeShutdown);
        });

        // Normal: after the Send work queued later (Send goes ahead of everything that waits), and — like all Normal work —
        // still before the input queued earlier (WPF ranks Input below Normal).
        Assert.Equal(["send", "posted", "input"], order);
    }

    [Fact]
    public void CreateUiContext_WithoutADispatcher_HasNone_AndSaysSoOnce()
    {
        var log = new TestLogger<UiThreadContext>();

        var ui = AppServices.CreateUiContext(null, log);

        Assert.Null(ui.Context);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("No UI thread dispatcher", entry.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The container holds one context, made from the dispatcher of the thread that builds it (the app builds it on the UI
    /// thread); built where there is none, it says so once.
    /// </summary>
    [Fact]
    public void Container_HasOneUiContext_FromTheBuildingThreadsDispatcher()
    {
        var root = Path.Combine(Path.GetTempPath(), "RemoteView.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new AppPaths(Path.Combine(root, "data"), Path.Combine(root, "data", "logs"), AppDataLocation.EnvironmentOverride);

            SynchronizationContext? onUiThread = null;
            var uiLoggers = new CollectingLoggerFactory();
            DispatcherThread.Run(dispatcher =>
            {
                using (var services = AppServices.Build(paths, uiLoggers))
                {
                    var ui = services.GetRequiredService<UiThreadContext>();
                    Assert.Same(ui, services.GetRequiredService<UiThreadContext>());
                    onUiThread = ui.Context;
                }

                dispatcher.InvokeShutdown();
            });
            Assert.IsType<DispatcherSynchronizationContext>(onUiThread);
            Assert.DoesNotContain(uiLoggers.Entries, entry => entry.Text.Contains("No UI thread dispatcher", StringComparison.Ordinal));

            var loggers = new CollectingLoggerFactory();
            DispatcherThread.RunWithoutDispatcher(() =>
            {
                using var services = AppServices.Build(paths, loggers);
                Assert.Null(services.GetRequiredService<UiThreadContext>().Context);
            });
            Assert.Single(loggers.Entries, entry => entry.Level == LogLevel.Warning && entry.Text.Contains("No UI thread dispatcher", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
