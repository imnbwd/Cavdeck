using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cavdeck.App.Controls;
using Cavdeck.App.Features.Explorer;
using Cavdeck.App.Localization;
using Cavdeck.Application.Analysis;
using Cavdeck.Application.Explorer;
using Cavdeck.Domain.Storage;
using Microsoft.Win32;

namespace Cavdeck.App.Features.StorageAnalysis;

public partial class StorageAnalyzerWindow : AppWindow
{
    private const int VisibleFoldersLimit = 1000;
    private static StorageAnalyzerWindow? _active;
    private readonly ExplorerService _explorer;
    private readonly StorageConnection _connection;
    private readonly Action<string, bool> _openLocation;
    private readonly Action<string> _copy;
    private readonly bool _startImmediately;
    private StorageAnalysisSession _session;
    private StorageAnalysisResult? _result;
    private CancellationTokenSource? _operation;
    private StorageAnalysisProgress? _progress;
    private string? _errorKey;
    private StorageFailure? _failure;
    private bool _byCount, _showLargest, _closeAfterScan, _closed, _exporting;

    public LocalizationService Texts { get; }
    public string ConnectionName => _connection.Name;

    private StorageAnalyzerWindow(LocalizationService texts, ExplorerService explorer, StorageConnection connection,
        string bucket, string prefix, bool startImmediately, Action<string, bool> openLocation, Action<string> copy)
    {
        Texts = texts;
        _explorer = explorer;
        _connection = connection;
        _session = explorer.CreateStorageAnalysis(connection, bucket, prefix);
        _startImmediately = startImmediately;
        _openLocation = openLocation;
        _copy = copy;
        InitializeComponent();
        DataContext = this;
        UseTexts(texts);
        Texts.PropertyChanged += OnLanguageChanged;
        ApplyLanguage();
        SetMode(false);
        ScopeText.Text = ObjectLayout.ObjectUri(_session.Bucket, _session.Prefix);
        ScopeText.ToolTip = ScopeText.Text;
        UpdateControls();
        Loaded += OnLoaded;
    }

    internal static void Open(LocalizationService texts, ExplorerService explorer, StorageConnection connection,
        string bucket, string prefix, bool confirmRoot, Action<string, bool> openLocation, Action<string> copy)
    {
        if (_active is { } existing)
        {
            if (existing._operation is not null || existing._exporting ||
                (existing._connection.Id == connection.Id &&
                    !new Cavdeck.Application.Connections.ConnectionChange(existing._connection, connection).RequiresReconnect &&
                    existing._session.Bucket == bucket &&
                    existing._session.Prefix == prefix))
            {
                if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                existing.Activate();
                return;
            }
            existing.Close();
        }
        var window = new StorageAnalyzerWindow(texts, explorer, connection, bucket, prefix,
            !confirmRoot, openLocation, copy) { Owner = System.Windows.Application.Current.MainWindow };
        _active = window;
        window.Show();
    }

    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        Loaded -= OnLoaded;
        if (_startImmediately) await ScanAsync(startOver: false);
    }

    private async void Scan_Click(object sender, RoutedEventArgs args) => await ScanAsync(startOver: true);
    private async void Continue_Click(object sender, RoutedEventArgs args) => await ScanAsync(startOver: false);
    private void Stop_Click(object sender, RoutedEventArgs args) => _operation?.Cancel();

    private async Task ScanAsync(bool startOver)
    {
        if (_operation is not null || _closed || _exporting) return;
        if (startOver)
        {
            _session = _explorer.CreateStorageAnalysis(_connection, _session.Bucket, _session.Prefix);
            _result = null;
            _progress = null;
            RenderResult();
        }
        _errorKey = null;
        _failure = null;
        using var operation = new CancellationTokenSource();
        _operation = operation;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => RenderProgress();
        timer.Start();
        UpdateControls();
        RenderProgress();
        try
        {
            _result = await Task.Run(() => _explorer.ScanStorageAsync(_session,
                update => Volatile.Write(ref _progress, update), operation.Token));
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            _result = _session.Result();
        }
        catch (Exception ex)
        {
            _result = _session.Result();
            _errorKey = "Analysis_Failed";
            _failure = (ex as StorageException)?.Failure;
        }
        finally
        {
            timer.Stop();
            _operation = null;
            if (!_closed)
            {
                if (_closeAfterScan) Close();
                else
                {
                    RenderResult();
                    UpdateControls();
                }
            }
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_operation is not null)
        {
            _closeAfterScan = true;
            _operation.Cancel();
            e.Cancel = true;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _operation?.Cancel();
        Texts.PropertyChanged -= OnLanguageChanged;
        if (ReferenceEquals(_active, this)) _active = null;
        base.OnClosed(e);
    }

    private void ApplyLanguage()
    {
        FolderNameColumn.Header = Texts["Explorer_CopyToFolder"];
        FolderShareColumn.Header = TypeShareColumn.Header = Texts["Analysis_Share"];
        TypeNameColumn.Header = Texts["Explorer_Kind"];
        KeyColumn.Header = Texts["Analysis_ObjectKey"];
        FileSizeColumn.Header = Texts["Analysis_BySize"];
        ModifiedColumn.Header = Texts["Analysis_Modified"];
        RenderResult();
        UpdateControls();
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LocalizationService.CurrentLanguage) && !_closed) ApplyLanguage();
    }

    private void ShowTotals(long bytes, long files, int folders)
    {
        SizeText.Text = ExplorerText.FormatBytes(bytes);
        SizeText.ToolTip = string.Format(Texts["FolderProperties_Bytes"], bytes);
        FilesText.Text = files.ToString("N0", CultureInfo.CurrentCulture);
        FoldersText.Text = folders.ToString("N0", CultureInfo.CurrentCulture);
    }

    private void RenderProgress()
    {
        var value = Volatile.Read(ref _progress);
        ShowTotals(value?.SizeBytes ?? 0, value?.Files ?? 0, value?.TopLevelFolders ?? 0);
        StatusText.Text = string.Format(Texts["Analysis_Progress"], value?.ListRequests ?? 0) +
            (_session.StartedAt == default ? "" : " · " + (DateTimeOffset.UtcNow - _session.StartedAt).ToString(@"hh\:mm\:ss"));
    }

    private sealed record DistributionRow(string Name, string Prefix, bool IsRootObjects, long SortValue,
        string Value, double Share, string ShareText);
    private sealed record FileRow(string Key, long SizeBytes, DateTimeOffset LastModified, string Size, string Modified);

    private void RenderResult()
    {
        if (_closed) return;
        var result = _result;
        FolderValueColumn.Header = TypeValueColumn.Header = Texts[_byCount ? "Analysis_ByCount" : "Analysis_BySize"];
        if (result is null)
        {
            SizeText.Text = FilesText.Text = FoldersText.Text = "—";
            SizeText.ToolTip = null;
            FolderGrid.ItemsSource = TypeGrid.ItemsSource = LargestGrid.ItemsSource = null;
            FolderLimitText.Visibility = Visibility.Collapsed;
            return;
        }
        ShowTotals(result.SizeBytes, result.Files, result.TopLevelFolders);
        var denominator = _byCount ? result.Files : result.SizeBytes;
        DistributionRow Row(string name, string prefix, bool root, long bytes, long files)
        {
            var value = _byCount ? files : bytes;
            var share = denominator == 0 ? 0 : 100d * value / denominator;
            return new(name, prefix, root, value, _byCount ? value.ToString("N0", CultureInfo.CurrentCulture)
                : ExplorerText.FormatBytes(value), share, (share / 100).ToString("P1", CultureInfo.CurrentCulture));
        }
        FolderGrid.ItemsSource = result.Folders
            .OrderByDescending(f => _byCount ? f.Files : f.SizeBytes).ThenBy(f => f.Prefix, StringComparer.Ordinal)
            .Take(VisibleFoldersLimit)
            .Select(f => Row(f.IsRootObjects ? Texts["Analysis_RootObjects"] : f.Prefix[result.Prefix.Length..],
                f.Prefix, f.IsRootObjects, f.SizeBytes, f.Files)).ToArray();
        FolderLimitText.Visibility = result.Folders.Count > VisibleFoldersLimit ? Visibility.Visible : Visibility.Collapsed;
        FolderLimitText.Text = string.Format(Texts["Analysis_FolderLimit"], VisibleFoldersLimit, result.Folders.Count);
        TypeGrid.ItemsSource = result.FileTypes.OrderByDescending(f => _byCount ? f.Files : f.SizeBytes)
            .Select(f => Row(Texts["Analysis_Type_" + f.Type], "", false, f.SizeBytes, f.Files)).ToArray();
        LargestGrid.ItemsSource = result.LargestFiles.Select(f => new FileRow(f.Key, f.SizeBytes, f.LastModified,
            ExplorerText.FormatBytes(f.SizeBytes), f.LastModified.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))).ToArray();
    }

    private void UpdateControls()
    {
        if (_closed) return;
        var running = _operation is not null;
        ScanButton.Content = Texts[_session.Status == AnalysisStatus.Ready ? "Analysis_Start" : "Analysis_Rescan"];
        ScanButton.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        ScanButton.IsEnabled = !_exporting;
        ContinueButton.Visibility = !running && _result?.CanContinue == true ? Visibility.Visible : Visibility.Collapsed;
        ContinueButton.IsEnabled = !_exporting;
        StopButton.Visibility = ScanProgress.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        CopyButton.IsEnabled = ExportButton.IsEnabled = !running && !_exporting && _result is not null;
        SizeMetric.IsEnabled = CountMetric.IsEnabled = !running;
        if (running) RenderProgress();
        else if (_errorKey is not null)
            StatusText.Text = Texts[_errorKey] + (_failure is null ? "" : " · " + ExplorerText.FailureTitle(Texts, _failure));
        else if (_result is { } r)
            StatusText.Text = string.Format(Texts[r.Status switch
            {
                AnalysisStatus.Completed => "Analysis_Completed",
                AnalysisStatus.LimitReached when r.CanContinue => "Analysis_LimitedContinue",
                AnalysisStatus.LimitReached => "Analysis_Limited",
                AnalysisStatus.Cancelled => "Analysis_Cancelled",
                _ => "Analysis_FailedReport"
            }], r.ListRequests, r.FinishedAt.ToLocalTime(), r.FinishedAt - r.StartedAt);
        else StatusText.Text = Texts["Analysis_Ready"];
        UpdateSelection();
    }

    private void SetMode(bool largest)
    {
        _showLargest = largest;
        OverviewPanel.Visibility = MetricButtons.Visibility = largest ? Visibility.Collapsed : Visibility.Visible;
        LargestPanel.Visibility = largest ? Visibility.Visible : Visibility.Collapsed;
        OverviewTab.Style = (Style)FindResource(largest ? "GhostButton" : "SecondaryButton");
        LargestTab.Style = (Style)FindResource(largest ? "SecondaryButton" : "GhostButton");
        SizeMetric.Style = (Style)FindResource(_byCount ? "GhostButton" : "SecondaryButton");
        CountMetric.Style = (Style)FindResource(_byCount ? "SecondaryButton" : "GhostButton");
        UpdateSelection();
    }

    private void Overview_Click(object sender, RoutedEventArgs args) => SetMode(false);
    private void Largest_Click(object sender, RoutedEventArgs args) => SetMode(true);
    private void SizeMetric_Click(object sender, RoutedEventArgs args) { _byCount = false; RenderResult(); SetMode(false); }
    private void CountMetric_Click(object sender, RoutedEventArgs args) { _byCount = true; RenderResult(); SetMode(false); }

    private void SelectionChanged(object sender, SelectionChangedEventArgs args) => UpdateSelection();
    private (string Key, bool File)? Selection() => _showLargest
        ? LargestGrid.SelectedItem is FileRow f ? (f.Key, true) : null
        : FolderGrid.SelectedItem is DistributionRow d ? (d.Prefix, false) : null;

    private void UpdateSelection()
    {
        if (OpenButton is null || CopyPathButton is null || AnalyzeFolderButton is null) return;
        var selected = Selection();
        var idle = _operation is null && !_exporting;
        OpenButton.IsEnabled = CopyPathButton.IsEnabled = idle && selected is not null;
        AnalyzeFolderButton.Visibility = _showLargest ? Visibility.Collapsed : Visibility.Visible;
        AnalyzeFolderButton.IsEnabled = idle && !_showLargest && FolderGrid.SelectedItem is DistributionRow
            { IsRootObjects: false } row && row.Prefix != _session.Prefix;
    }

    private void Open_Click(object sender, RoutedEventArgs args) => OpenSelected();
    private void OpenSelected()
    {
        if (!OpenButton.IsEnabled || Selection() is not { } selected) return;
        _openLocation(selected.Key, selected.File);
        Owner?.Activate();
    }

    private static bool IsRowDoubleClick(MouseButtonEventArgs args)
    {
        if (args.OriginalSource is not DependencyObject source) return false;
        for (var node = source; node is Visual; node = VisualTreeHelper.GetParent(node))
        {
            if (node is DataGridRow) return true;
            if (node is DataGrid) break;
        }
        return false;
    }
    private void Folder_DoubleClick(object sender, MouseButtonEventArgs args)
    { if (IsRowDoubleClick(args)) OpenSelected(); }
    private void File_DoubleClick(object sender, MouseButtonEventArgs args)
    { if (IsRowDoubleClick(args)) OpenSelected(); }

    private void CopyPath_Click(object sender, RoutedEventArgs args)
    { if (Selection() is { } selected) _copy(ObjectLayout.ObjectUri(_session.Bucket, selected.Key)); }

    private async void AnalyzeFolder_Click(object sender, RoutedEventArgs args)
    {
        if (!AnalyzeFolderButton.IsEnabled || FolderGrid.SelectedItem is not DistributionRow row) return;
        _session = _explorer.CreateStorageAnalysis(_connection, _session.Bucket, row.Prefix);
        ScopeText.Text = ObjectLayout.ObjectUri(_session.Bucket, _session.Prefix);
        ScopeText.ToolTip = ScopeText.Text;
        await ScanAsync(startOver: true);
    }

    private void Copy_Click(object sender, RoutedEventArgs args)
    {
        if (_result is not { } r) return;
        _copy(string.Join(Environment.NewLine, ConnectionName, ObjectLayout.ObjectUri(r.Bucket, r.Prefix),
            Texts["FolderProperties_TotalSize"] + ": " + ExplorerText.FormatBytes(r.SizeBytes),
            Texts["FolderProperties_Files"] + ": " + r.Files.ToString("N0"),
            Texts["Analysis_TopLevelFolders"] + ": " + r.TopLevelFolders.ToString("N0"),
            StatusText.Text, Texts["FolderProperties_Hint"]));
    }

    private async void Export_Click(object sender, RoutedEventArgs args)
    {
        if (_result is not { } r || _exporting) return;
        var dialog = new SaveFileDialog
        {
            Title = Texts["Analysis_Export"], Filter = Texts["Analysis_JsonFilter"], DefaultExt = ".json",
            AddExtension = true, FileName = "storage-analysis.json"
        };
        if (dialog.ShowDialog(this) != true) return;
        _exporting = true;
        UpdateControls();
        try
        {
            var json = await Task.Run(() => JsonSerializer.Serialize(r,
                new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
            await File.WriteAllTextAsync(dialog.FileName, json);
            if (!_closed) StatusText.Text += " · " + Texts["Analysis_Exported"];
        }
        catch (Exception)
        {
            if (!_closed) StatusText.Text += " · " + Texts["Analysis_ExportFailed"];
        }
        finally
        {
            _exporting = false;
            if (!_closed)
            {
                ScanButton.IsEnabled = ContinueButton.IsEnabled = CopyButton.IsEnabled = ExportButton.IsEnabled = true;
                UpdateSelection();
            }
        }
    }
}
