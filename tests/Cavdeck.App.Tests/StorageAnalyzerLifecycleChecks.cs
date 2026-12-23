using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Cavdeck.App.Features.StorageAnalysis;
using Cavdeck.App.Localization;
using Cavdeck.Application.Explorer;
using Cavdeck.Domain.Storage;
using Xunit;
using WpfApplication = System.Windows.Application;

namespace Cavdeck.App.Tests;

public sealed partial class ExplorerConnectionReconnectTests
{
    // Use the existing Application/STA fixture and actual analyzer window.
    internal static void VerifyStorageAnalyzerLifecycle(WpfApplication app)
    {
        var owner = new Window { Width = 640, Height = 480, ShowInTaskbar = false };
        app.MainWindow = owner;
        owner.Show();
        var connection = new StorageConnection(Guid.NewGuid(), "Analysis test", StorageProviderKind.Minio,
            "http://localhost:9000", "us-east-1", "test");
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider
        {
            ExactList = async token =>
            {
                started.TrySetResult(true);
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                finally { cancelled.TrySetResult(token.IsCancellationRequested); }
                throw new InvalidOperationException("The test scan must be cancelled.");
            }
        };
        var texts = new LocalizationService();
        var explorer = new ExplorerService(provider);
        bool Open(StorageConnection scope, string prefix) =>
            StorageAnalyzerWindow.Open(texts, explorer, scope, "assets", prefix,
                confirmRoot: true, (_, _) => { }, _ => { });

        try
        {
            Assert.True(Open(connection, ""));
            var window = Assert.Single(app.Windows.OfType<StorageAnalyzerWindow>());
            var start = Assert.IsType<Button>(window.FindName("StartScanButton"));
            Assert.True(start.IsVisible && start.IsEnabled);
            // Raise the event from a dispatcher operation, as a real button
            // click would. An arbitrary STA thread alone does not install the
            // WPF SynchronizationContext needed by the async scan continuation.
            app.Dispatcher.InvokeAsync(() => start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            PumpUntil(() => started.Task.IsCompleted);

            // Same scope may bring the existing window forward; other scopes
            // must not be silently replaced with its report.
            Assert.True(Open(connection, ""));
            Assert.False(Open(connection, "other/"));
            Assert.Same(window, Assert.Single(app.Windows.OfType<StorageAnalyzerWindow>()));
            Assert.False(StorageAnalyzerWindow.InvalidateConnection(Guid.NewGuid()));
            Assert.True(window.IsVisible);

            Assert.True(StorageAnalyzerWindow.InvalidateConnection(connection.Id));
            Assert.False(window.IsVisible);
            PumpUntil(() => cancelled.Task.IsCompleted && !app.Windows.OfType<StorageAnalyzerWindow>().Contains(window));
            Assert.True(cancelled.Task.Result);

            // A new connection revision can open normally and cannot reuse
            // the cancelled old report or automatically issue root requests.
            Assert.True(Open(connection with { ClientRevision = 1 }, ""));
            var fresh = Assert.Single(app.Windows.OfType<StorageAnalyzerWindow>());
            Assert.NotSame(window, fresh);
            Assert.True(Assert.IsType<Button>(fresh.FindName("StartScanButton")).IsVisible);
            Assert.True(StorageAnalyzerWindow.InvalidateConnection(connection.Id));
            Assert.Empty(app.Windows.OfType<StorageAnalyzerWindow>());
        }
        finally
        {
            StorageAnalyzerWindow.InvalidateConnection(connection.Id);
            owner.Close();
        }
    }

    private static void PumpUntil(Func<bool> predicate)
    {
        if (predicate()) return;
        var frame = new DispatcherFrame();
        var deadline = Environment.TickCount64 + 10000;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) =>
        {
            if (predicate() || Environment.TickCount64 >= deadline)
                frame.Continue = false;
        };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Assert.True(predicate(), "Storage Analyzer lifecycle did not complete.");
    }
}
