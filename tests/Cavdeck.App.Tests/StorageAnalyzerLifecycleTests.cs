using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using Cavdeck.App.Controls;
using Cavdeck.App.Features.StorageAnalysis;
using Cavdeck.App.Localization;
using Cavdeck.Application.Abstractions;
using Cavdeck.Application.Connections;
using Cavdeck.Application.Explorer;
using Cavdeck.Domain.Storage;
using Xunit;

namespace Cavdeck.App.Tests;

[Collection(WpfApplicationCollection.Name)]
public sealed class StorageAnalyzerLifecycleTests(WpfApplicationTestHost host)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invalidating_a_running_connection_cancels_scan_and_disables_old_scope(bool deleted)
    {
        host.RunAsync("Light", async app =>
        {
            var provider = new Provider { Block = true };
            var connection = Connection();
            var texts = new LocalizationService();
            var owner = new Window { Width = 500, Height = 400, ShowInTaskbar = false };
            app.MainWindow = owner;
            owner.Show();
            StorageAnalyzerWindow? window = null;
            try
            {
                StorageAnalyzerWindow.Open(texts, new ExplorerService(provider), connection, "assets", "",
                    true, new DialogService(texts), (_, _) => null, _ => { });
                window = Assert.Single(app.Windows.OfType<StorageAnalyzerWindow>());
                Click(window, "StartScanButton");
                await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

                // Reopening another scope while busy must not silently replace this one.
                var notice = app.Dispatcher.InvokeAsync(() =>
                {
                    var dialog = Assert.Single(app.Windows.OfType<AppDialog>());
                    try
                    {
                        Assert.Equal(texts["Analysis_BusyScope"], ((TextBlock)dialog.FindName("MessageText")).Text);
                    }
                    finally { dialog.Close(); }
                }, DispatcherPriority.ApplicationIdle);
                StorageAnalyzerWindow.Open(texts, new ExplorerService(provider), connection, "assets", "other/",
                    false, new DialogService(texts), (_, _) => null, _ => { });
                await notice.Task;
                Assert.Same(window, Assert.Single(app.Windows.OfType<StorageAnalyzerWindow>()));
                Assert.Equal(1, provider.Requests);

                // Unrelated updates and read-only/name changes leave a read-only scan intact.
                StorageAnalyzerWindow.OnConnectionDeleted(Guid.NewGuid());
                StorageAnalyzerWindow.OnConnectionUpdated(new ConnectionChange(connection,
                    connection with { Name = "Renamed", IsReadOnly = true }));
                Assert.False(provider.Token.IsCancellationRequested);

                if (deleted)
                    StorageAnalyzerWindow.OnConnectionDeleted(connection.Id);
                else
                    StorageAnalyzerWindow.OnConnectionUpdated(new ConnectionChange(connection,
                        connection with { KeyPrefix = "restricted/" }));

                Assert.True(provider.Token.IsCancellationRequested);
                await WaitUntil(() => !Button(window, "StopButton").IsVisible);
                Assert.Equal(texts[deleted ? "Analysis_ConnectionDeleted" : "Analysis_ConnectionChanged"],
                    ((TextBlock)window.FindName("StatusText")).Text);
                foreach (var name in new[] { "StartScanButton", "ScanButton", "ContinueButton", "CopyButton",
                             "ExportButton", "BackButton", "OpenButton", "AnalyzeFolderButton", "CopyPathButton" })
                    Assert.False(Button(window, name).IsEnabled, name);
                Assert.Null(((DataGrid)window.FindName("FolderGrid")).ItemsSource);
                Assert.Equal(1, provider.Requests);
            }
            finally
            {
                window?.Close();
                owner.Close();
            }
        });
    }

    [Fact]
    public void Export_recomputes_actions_and_connection_removal_discards_completed_report()
    {
        host.RunAsync("Dark", async app =>
        {
            var provider = new Provider();
            var connection = Connection();
            var texts = new LocalizationService();
            var owner = new Window { Width = 500, Height = 400, ShowInTaskbar = false };
            app.MainWindow = owner;
            owner.Show();
            StorageAnalyzerWindow? window = null;
            try
            {
                StorageAnalyzerWindow.Open(texts, new ExplorerService(provider), connection, "assets", "",
                    true, new DialogService(texts), (_, _) => null, _ => { });
                window = Assert.Single(app.Windows.OfType<StorageAnalyzerWindow>());
                Click(window, "StartScanButton");
                await WaitUntil(() => Button(window, "ExportButton").IsEnabled);
                Assert.True(Button(window, "CopyButton").IsEnabled);
                Assert.False(Button(window, "ContinueButton").IsEnabled);
                Assert.False(Button(window, "BackButton").IsEnabled);

                var folders = (DataGrid)window.FindName("FolderGrid");
                var filter = (TextBox)window.FindName("FilterInput");
                folders.SelectedIndex = 0;
                Assert.True(Button(window, "OpenButton").IsEnabled);
                Click(window, "CountMetric");
                Assert.NotNull(folders.SelectedItem);
                Assert.True(Button(window, "OpenButton").IsEnabled);

                filter.Text = "does-not-match";
                await WaitUntil(() => ((TextBlock)window.FindName("FolderEmptyText")).IsVisible);
                Assert.Null(folders.SelectedItem);
                Assert.False(Button(window, "OpenButton").IsEnabled);
                filter.Clear();
                await WaitUntil(() => folders.Items.Count > 0);
                Assert.Null(folders.SelectedItem);
                Assert.False(((TextBlock)window.FindName("FolderEmptyText")).IsVisible);
                Assert.Equal(1, provider.Requests);

                var directory = Directory.CreateTempSubdirectory("cavdeck-analysis-");
                try
                {
                    var report = Path.Combine(directory.FullName, "report.json");
                    await window.ExportAsync(() =>
                    {
                        Assert.False(Button(window, "ExportButton").IsEnabled);
                        Assert.False(Button(window, "ScanButton").IsEnabled);
                        return (report, false);
                    });
                    Assert.True(File.Exists(report));
                    Assert.Contains(texts["Analysis_Exported"], ((TextBlock)window.FindName("StatusText")).Text);
                    Assert.Contains("report.json", ((TextBlock)window.FindName("StatusText")).Text);
                    Assert.True(Button(window, "ExportButton").IsEnabled);
                    Assert.False(Button(window, "ContinueButton").IsEnabled);
                    Assert.False(Button(window, "BackButton").IsEnabled);

                    await window.ExportAsync(() => (Path.Combine(directory.FullName, "missing", "report.csv"), true));
                    Assert.Contains(texts["Analysis_ExportFailed"], ((TextBlock)window.FindName("StatusText")).Text);
                    Assert.True(Button(window, "ScanButton").IsEnabled);
                    Assert.False(Button(window, "ContinueButton").IsEnabled);
                    Assert.False(Button(window, "BackButton").IsEnabled);

                    // Connection invalidation can occur while the modal file picker is open.
                    await window.ExportAsync(() =>
                    {
                        StorageAnalyzerWindow.OnConnectionDeleted(connection.Id);
                        return (Path.Combine(directory.FullName, "must-not-exist.json"), false);
                    });
                    Assert.False(File.Exists(Path.Combine(directory.FullName, "must-not-exist.json")));
                }
                finally { directory.Delete(recursive: true); }

                Assert.False(Button(window, "CopyButton").IsEnabled);
                Assert.False(Button(window, "ExportButton").IsEnabled);
                Assert.Equal(texts["Analysis_ConnectionDeleted"], ((TextBlock)window.FindName("StatusText")).Text);
                Assert.Null(((DataGrid)window.FindName("FolderGrid")).ItemsSource);
            }
            finally
            {
                window?.Close();
                owner.Close();
            }
        });
    }

    private static Button Button(Window window, string name) => (Button)window.FindName(name);
    private static void Click(Window window, string name) =>
        Button(window, name).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private static StorageConnection Connection() => new(Guid.NewGuid(), "Local", StorageProviderKind.Minio,
        "http://127.0.0.1:9000", "us-east-1", "test", RestrictedBucket: "assets");

    private sealed class Provider : IObjectStorageProvider, IObjectStorageProviderFactory
    {
        public bool Block { get; init; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token { get; private set; }
        public int Requests { get; private set; }
        public StorageProviderKind Kind => StorageProviderKind.Minio;
        public ProviderCapabilities Capabilities => ConnectionPlanner.Capabilities(Kind);
        public IObjectStorageProvider Create(StorageProviderKind kind) => this;

        public async Task<PrefixPage> ListExactPageAsync(StorageConnection connection, string bucket, string prefix,
            bool recursive, string? continuationToken, int pageSize, CancellationToken cancellationToken)
        {
            Requests++;
            Token = cancellationToken;
            Started.SetResult();
            if (Block) await Task.Delay(Timeout.Infinite, cancellationToken);
            return new PrefixPage([], [new StorageObject(bucket, prefix + "notes.txt", 4,
                DateTimeOffset.UnixEpoch, "etag", "text/plain")], null);
        }

        public Task<IReadOnlyList<StorageBucket>> ListBucketsAsync(StorageConnection connection, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<StoragePage<StorageObject>> ListObjectsAsync(StorageConnection connection, string bucket, string prefix, string? continuationToken, int pageSize, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PrefixPage> ListPrefixAsync(StorageConnection connection, string bucket, string prefix, string? continuationToken, int pageSize, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ObjectExistsAsync(StorageConnection connection, string bucket, string key, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task CopyObjectAsync(StorageConnection connection, string sourceBucket, string sourceKey, string destinationBucket, string destinationKey, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task UploadAsync(StorageConnection connection, string bucket, string key, System.IO.Stream content, string? contentType, IProgress<long>? progress, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DownloadAsync(StorageConnection connection, string bucket, string key, System.IO.Stream destination, IProgress<long>? progress, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(StorageConnection connection, string bucket, string key, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ObjectHead> HeadObjectAsync(StorageConnection connection, string bucket, string key, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ObjectBody> ReadObjectAsync(StorageConnection connection, string bucket, string key, int maxBytes, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ObjectHead> ReplaceObjectAsync(StorageConnection connection, string bucket, string key, System.IO.Stream content, string? contentType, string? ifMatchETag, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
