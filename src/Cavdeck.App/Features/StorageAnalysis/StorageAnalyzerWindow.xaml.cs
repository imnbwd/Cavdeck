using System.ComponentModel;
using System.Text;
using System.Windows.Automation;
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
using Cavdeck.Application.Connections;
using Cavdeck.Application.Explorer;
using Cavdeck.Domain.Storage;
using Microsoft.Win32;

namespace Cavdeck.App.Features.StorageAnalysis;

public partial class StorageAnalyzerWindow : AppWindow
{
    private const int VisibleFoldersLimit = 1000;
    private static StorageAnalyzerWindow? _active;
    private static readonly StorageAnalysisCache Cache = new();
    private readonly Stack<string> _history = new();
    private readonly DispatcherTimer _filterTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private enum ViewMode { Overview, Map, Breakdown, Largest }
    private ViewMode _mode;
    private bool _cached;
    private DistributionRow? _mapSelection;
    private DistributionRow[] _mapRows = [];
    private readonly List<Button> _mapButtons = [];
    private readonly ExplorerService _explorer;
    private readonly StorageConnection _connection;
    private Func<string, bool, string?> _openLocation;
    private readonly DialogService _dialogs;
    private readonly Action<string> _copy;
    private readonly bool _startImmediately;
    private StorageAnalysisSession _session;
    private StorageAnalysisResult? _result;
    private CancellationTokenSource? _operation;
    private StorageAnalysisProgress? _progress;
    private string? _errorKey, _invalidatedKey, _exportStatusKey;
    private string? _exportedPath;
    private StorageFailure? _failure;
    private bool _byCount, _closeAfterScan, _closed, _exporting;

    public LocalizationService Texts { get; }
    public string ConnectionName => _connection.Name;

    private StorageAnalyzerWindow(LocalizationService texts, ExplorerService explorer, StorageConnection connection,
        string bucket, string prefix, bool startImmediately, DialogService dialogs, Func<string, bool, string?> openLocation, Action<string> copy)
    {
        Texts = texts;
        _explorer = explorer;
        _connection = connection;
        _session = explorer.CreateStorageAnalysis(connection, bucket, prefix);
        _result = Cache.Find(connection, _session.Bucket, _session.Prefix, DateTimeOffset.UtcNow);
        _cached = _result is not null;
        _startImmediately = startImmediately && !_cached;
        _dialogs = dialogs;
        _openLocation = openLocation;
        _copy = copy;
        InitializeComponent();
        DataContext = this;
        UseTexts(texts);
        Texts.PropertyChanged += OnLanguageChanged;
        ApplyLanguage();
        _filterTimer.Tick += (_, _) =>
        {
            _filterTimer.Stop();
            if (!_closed) RenderLists();
        };
        SetMode(ViewMode.Overview);
        ScopeText.Text = ObjectLayout.ObjectUri(_session.Bucket, _session.Prefix);
        ScopeText.ToolTip = PathTooltip(ScopeText.Text);
        UpdateControls();
        Loaded += OnLoaded;
    }

    internal static void Open(LocalizationService texts, ExplorerService explorer, StorageConnection connection,
        string bucket, string prefix, bool confirmRoot, DialogService dialogs, Func<string, bool, string?> openLocation, Action<string> copy)
    {
        if (_active is { } existing)
        {
            var sameScope = existing._invalidatedKey is null &&
                existing._connection.Id == connection.Id &&
                !new ConnectionChange(existing._connection, connection).RequiresReconnect &&
                existing._session.Bucket == bucket &&
                existing._session.Prefix == (prefix.Length == 0 ? connection.KeyPrefix ?? "" : prefix);
            if (existing._operation is not null || existing._exporting || sameScope)
            {
                if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                existing.Activate();
                if (sameScope) existing._openLocation = openLocation;
                if (!sameScope)
                    existing.ShowNotice("Analysis_BusyScope");
                return;
            }
            existing.Close();
        }
        var window = new StorageAnalyzerWindow(texts, explorer, connection, bucket, prefix,
            !confirmRoot, dialogs, openLocation, copy) { Owner = System.Windows.Application.Current.MainWindow };
        _active = window;
        window.Show();
    }

    // Shell connection events are independent of the Explorer tab that opened this window.
    internal static void OnConnectionUpdated(ConnectionChange change)
    {
        if (change.RequiresReconnect)
            InvalidateConnection(change.Current.Id, "Analysis_ConnectionChanged");
    }

    internal static void OnConnectionDeleted(Guid id) =>
        InvalidateConnection(id, "Analysis_ConnectionDeleted");

    private static void InvalidateConnection(Guid id, string messageKey)
    {
        Cache.RemoveConnection(id);
        if (_active is not { } window || window._connection.Id != id) return;
        window._invalidatedKey = messageKey;
        window._operation?.Cancel();
        window._result = null;
        window._cached = false;
        window._history.Clear();
        window._exportStatusKey = null;
        window._exportedPath = null;
        window.RenderResult();
        window.UpdateControls();
    }

    private void ShowNotice(string key) => _dialogs.Show(this, new DialogRequest
    {
        Title = Texts["Analysis_Title"],
        Message = Texts[key],
        PrimaryText = Texts["Dialog_Close"]
    });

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
        if (_operation is not null || _closed || _exporting || _invalidatedKey is not null) return;
        if (startOver)
        {
            Cache.Remove(_connection, _session.Bucket, _session.Prefix);
            _cached = false;
            _session = _explorer.CreateStorageAnalysis(_connection, _session.Bucket, _session.Prefix);
            _result = null;
            _progress = null;
            RenderResult();
        }
        _errorKey = null;
        _exportStatusKey = null;
        _exportedPath = null;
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
            var result = await Task.Run(() => _explorer.ScanStorageAsync(_session,
                update => Volatile.Write(ref _progress, update), operation.Token));
            // A connection may have changed even after the provider returned its last page.
            if (_invalidatedKey is null && !_closed)
            {
                _result = result;
                Cache.Store(_connection, result, DateTimeOffset.UtcNow);
            }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            if (_invalidatedKey is null) _result = _session.Result();
        }
        catch (Exception ex)
        {
            if (_invalidatedKey is null) _result = _session.Result();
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
        _filterTimer.Stop();
        _operation?.Cancel();
        Texts.PropertyChanged -= OnLanguageChanged;
        if (ReferenceEquals(_active, this)) _active = null;
        base.OnClosed(e);
    }

    private void HeaderLayout_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (ScopePanel is null || HeaderActions is null) return;
        var compact = args.NewSize.Width < 820;
        var row = compact ? 1 : 0;
        if (Grid.GetRow(HeaderActions) == row) return;
        Grid.SetColumnSpan(ScopePanel, compact ? 2 : 1);
        Grid.SetRow(HeaderActions, row);
        Grid.SetColumn(HeaderActions, compact ? 0 : 1);
        Grid.SetColumnSpan(HeaderActions, compact ? 2 : 1);
        ScopePanel.Margin = compact ? new Thickness(0, 0, 0, 6) : new Thickness(0, 0, 16, 0);
    }

    // A WPF Border's CornerRadius does not clip its child. The largest-file header
    // reaches the frame, so clip the local surface to keep its rounded corners clean.
    private void LargestPanel_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (sender is Border panel)
        {
            var radius = panel.CornerRadius.TopLeft;
            panel.Clip = new RectangleGeometry(new Rect(args.NewSize), radius, radius);
        }
    }

    private void ScopeDetails_Click(object sender, RoutedEventArgs args) => ShowNotice("FolderProperties_Hint");

    private void ApplyLanguage()
    {
        FolderNameColumn.Header = Texts["Explorer_CopyToFolder"];
        FolderShareColumn.Header = TypeShareColumn.Header = SizeRangeShareColumn.Header = AgeRangeShareColumn.Header = Texts["Analysis_Share"];
        SizeRangeNameColumn.Header = AgeRangeNameColumn.Header = Texts["Analysis_Range"];
        TypeNameColumn.Header = Texts["Explorer_Kind"];
        KeyColumn.Header = Texts["Analysis_ObjectKey"];
        FileSizeColumn.Header = Texts["Analysis_BySize"];
        ModifiedColumn.Header = Texts["Analysis_Modified"];
        UpdateFilterPrompt();
        UpdateChoiceStyles();
        RenderResult(preserveSelection: true);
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
        if (_invalidatedKey is not null) return;
        var value = Volatile.Read(ref _progress);
        ShowTotals(value?.SizeBytes ?? 0, value?.Files ?? 0, value?.TopLevelFolders ?? 0);
        StatusText.Text = string.Format(Texts["Analysis_Progress"], RequestText(value?.ListRequests ?? 0)) +
            (_session.StartedAt == default ? "" : " · " + DurationText(DateTimeOffset.UtcNow - _session.StartedAt));
    }

    private string RequestText(long count) => StorageAnalysisDisplayText.FormatRequests(count, CultureInfo.CurrentCulture, key => Texts[key]);
    private string DurationText(TimeSpan duration) => StorageAnalysisDisplayText.FormatDuration(duration, CultureInfo.CurrentCulture, key => Texts[key]);

    private sealed record DistributionRow(string Name, string Prefix, bool IsRootObjects, long SortValue,
        string Value, double Share, string ShareText)
    {
        public string FullPath { get; init; } = "";
        public ObjectFileKind FileKind => IsRootObjects ? ObjectFileKind.File : ObjectFileKind.Folder;
        public FileIconKind IconKind => FileIconKind.Default;
    }

    private sealed record FileRow(string Key, long SizeBytes, DateTimeOffset LastModified, string Size, string Modified)
    {
        // S3 keys always use '/' for logical folder separators, independent of the host OS.
        private string Name => Key[(Key.LastIndexOf('/') + 1)..];
        public ObjectFileKind FileKind => ObjectFileKinds.Classify(Name, folder: false);
        public FileIconKind IconKind => FileIconKinds.Classify(Name, folder: false);
    }

    private DistributionRow Row(string name, string prefix, bool root, long bytes, long files)
    {
        var value = _byCount ? files : bytes;
        var denominator = _result is { } r ? (_byCount ? r.Files : r.SizeBytes) : 0;
        var share = denominator == 0 ? 0 : 100d * value / denominator;
        return new(name, prefix, root, value, _byCount ? value.ToString("N0", CultureInfo.CurrentCulture)
            : ExplorerText.FormatBytes(value), share, StorageAnalysisDisplayText.FormatShare(share, CultureInfo.CurrentCulture));
    }

    private DistributionRow FolderRow(FolderUsage f) => Row(f.IsRootObjects ? Texts["Analysis_RootObjects"]
        : f.Prefix[_result!.Prefix.Length..], f.Prefix, f.IsRootObjects, f.SizeBytes, f.Files)
        with { FullPath = ObjectLayout.ObjectUri(_result!.Bucket, f.Prefix) };

    private void RenderResult(bool preserveSelection = false)
    {
        if (_closed) return;
        var previousMap = preserveSelection ? _mapSelection : null;
        FolderValueColumn.Header = TypeValueColumn.Header = SizeRangeValueColumn.Header = AgeRangeValueColumn.Header =
            Texts[_byCount ? "Analysis_ByCount" : "Analysis_BySize"];
        if (_result is not { } result)
        {
            SizeText.Text = FilesText.Text = FoldersText.Text = "—";
            SizeText.ToolTip = null;
            FolderGrid.ItemsSource = TypeGrid.ItemsSource = LargestGrid.ItemsSource = null;
            SizeRangeGrid.ItemsSource = AgeRangeGrid.ItemsSource = null;
            FolderLimitPanel.Visibility = Visibility.Collapsed;
            LargestCountPanel.Visibility = Visibility.Collapsed;
            LargestCountText.Text = "";
            FolderEmptyText.Visibility = TypeEmptyText.Visibility = LargestEmptyText.Visibility = Visibility.Collapsed;
            _mapRows = [];
        }
        else
        {
            ShowTotals(result.SizeBytes, result.Files, result.TopLevelFolders);
            RenderLists(preserveSelection);
            SetEmptyState(TypeEmptyText, result, result.FileTypes.Count, result.FileTypes.Count, "Analysis_EmptyFiles");
            TypeGrid.ItemsSource = result.FileTypes.OrderByDescending(f => _byCount ? f.Files : f.SizeBytes)
                .Select(f => Row(Texts["Analysis_Type_" + f.Type], "", false, f.SizeBytes, f.Files)).ToArray();
            SizeRangeGrid.ItemsSource = result.SizeRanges.Select(f => Row(Texts["Analysis_Size_" + f.Range],
                "", false, f.SizeBytes, f.Files)).ToArray();
            AgeRangeGrid.ItemsSource = result.AgeRanges.Select(f => Row(Texts["Analysis_Age_" + f.Range],
                "", false, f.SizeBytes, f.Files)).ToArray();
            _mapRows = BuildMapRows(result);
        }
        _mapSelection = previousMap is null ? null : _mapRows.FirstOrDefault(row => SameFolder(row, previousMap));
        RenderMap();
        UpdateSelection();
    }

    private static bool SameFolder(DistributionRow left, DistributionRow right) =>
        left.IsRootObjects == right.IsRootObjects && string.Equals(left.Prefix, right.Prefix, StringComparison.Ordinal);

    private void RenderLists(bool preserveSelection = true)
    {
        if (_result is not { } result) return;
        var oldFolder = preserveSelection ? FolderGrid.SelectedItem as DistributionRow : null;
        var oldFile = preserveSelection ? LargestGrid.SelectedItem as FileRow : null;
        var query = FilterInput.Text;
        bool Matches(string name) => query.Length == 0 || name.Contains(query, StringComparison.OrdinalIgnoreCase);
        var folders = result.Folders.Where(f => Matches(f.Prefix) ||
                (f.IsRootObjects && Matches(Texts["Analysis_RootObjects"]))).ToArray();
        var visible = folders.OrderByDescending(f => _byCount ? f.Files : f.SizeBytes)
            .ThenBy(f => f.Prefix, StringComparer.Ordinal).Take(VisibleFoldersLimit).Select(FolderRow).ToArray();
        FolderGrid.ItemsSource = visible;
        FolderGrid.SelectedItem = oldFolder is null ? null : visible.FirstOrDefault(row => SameFolder(row, oldFolder));
        SetEmptyState(FolderEmptyText, result, result.Folders.Count, visible.Length, "Analysis_EmptyScope");
        FolderLimitPanel.Visibility = folders.Length > VisibleFoldersLimit || query.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        FolderLimitText.Text = query.Length == 0
            ? string.Format(Texts["Analysis_FolderLimit"], visible.Length, folders.Length)
            : string.Format(Texts["Analysis_FilterFolders"], visible.Length, folders.Length, result.Folders.Count);
        var largest = result.LargestFiles.Where(f => Matches(f.Key)).Select(f => new FileRow(f.Key, f.SizeBytes, f.LastModified,
            ExplorerText.FormatBytes(f.SizeBytes), f.LastModified.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))).ToArray();
        LargestGrid.ItemsSource = largest;
        LargestGrid.SelectedItem = oldFile is null ? null : largest.FirstOrDefault(row => string.Equals(row.Key, oldFile.Key, StringComparison.Ordinal));
        SetEmptyState(LargestEmptyText, result, result.LargestFiles.Count, largest.Length, "Analysis_EmptyFiles");
        LargestCountPanel.Visibility = Visibility.Visible;
        LargestCountText.Text = string.Format(Texts["Analysis_FilterLargest"], largest.Length, result.LargestFiles.Count, result.Files);
        UpdateSelection();
    }

    private void SetEmptyState(TextBlock label, StorageAnalysisResult result, int available, int visible, string emptyKey)
    {
        var key = StorageAnalysisDisplayText.EmptyListKey(result.Status, available, visible, emptyKey);
        label.Text = key is null ? "" : Texts[key];
        label.Visibility = key is null || _operation is not null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Filter_Changed(object sender, TextChangedEventArgs args)
    {
        if (!IsLoaded || _closed) return;
        UpdateClearFilter();
        _filterTimer.Stop();
        _filterTimer.Start();
    }

    private void UpdateFilterPrompt()
    {
        var prompt = Texts[_mode == ViewMode.Largest ? "Analysis_FilterFilesPlaceholder" : "Analysis_FilterFoldersPlaceholder"];
        InputAssist.SetPlaceholder(FilterInput, prompt);
        AutomationProperties.SetName(FilterInput, prompt);
    }

    private void UpdateClearFilter()
    {
        var hasText = FilterInput.Text.Length > 0;
        ClearFilterButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        ClearFilterButton.IsEnabled = hasText && _operation is null && _invalidatedKey is null;
    }

    private void ClearFilter_Click(object sender, RoutedEventArgs args)
    {
        FilterInput.Clear();
        FilterInput.Focus();
    }

    private void Analyzer_PreviewKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control &&
            FilterInput.IsVisible && FilterInput.IsEnabled)
        {
            FilterInput.Focus();
            FilterInput.SelectAll();
            args.Handled = true;
        }
        else if (args.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None &&
            FilterInput.IsVisible && FilterInput.IsEnabled && FilterInput.Text.Length > 0)
        {
            ClearFilter_Click(sender, args);
            args.Handled = true;
        }
        else if (args.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && OpenButton.IsEnabled &&
            ((_mode == ViewMode.Overview && FolderGrid.IsKeyboardFocusWithin) ||
             (_mode == ViewMode.Largest && LargestGrid.IsKeyboardFocusWithin)) && IsRowSource(args.OriginalSource))
        {
            args.Handled = true;
            OpenSelected();
        }
    }

    private void Filter_KeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Escape || FilterInput.Text.Length == 0) return;
        FilterInput.Clear();
        args.Handled = true;
    }

    // A single bounded map of the full observed scope. Smaller groups are aggregated,
    // not omitted; zero-weight groups remain available in the table and exports.
    private DistributionRow[] BuildMapRows(StorageAnalysisResult result)
    {
        const int limit = 24;
        var groups = result.Folders.Where(f => (_byCount ? f.Files : f.SizeBytes) > 0)
            .OrderByDescending(f => _byCount ? f.Files : f.SizeBytes).ThenBy(f => f.Prefix, StringComparer.Ordinal).ToArray();
        var rows = groups.Take(limit).Select(FolderRow).ToList();
        if (groups.Length > limit)
        {
            var rest = groups.Skip(limit).ToArray();
            rows.Add(Row(string.Format(Texts["Analysis_MapOther"], rest.Length), "", false,
                rest.Sum(f => f.SizeBytes), rest.Sum(f => f.Files)));
        }
        return rows.ToArray();
    }

    private bool IsAggregate(DistributionRow row) => !row.IsRootObjects && row.Prefix.Length == 0;

    private void Map_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (IsLoaded) RenderMap();
    }

    private void RenderMap()
    {
        if (MapCanvas is null || MapEmptyText is null || MapHintText is null) return;
        MapHintText.Text = Texts[_byCount ? "Analysis_MapFilesHint" : "Analysis_MapSizeHint"];
        MapCanvas.Children.Clear();
        _mapButtons.Clear();
        MapEmptyText.Visibility = _mapRows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_mode != ViewMode.Map) return;
        foreach (var cell in TreemapLayout.Arrange(_mapRows.Select(r => r.SortValue).ToArray(),
                     MapCanvas.ActualWidth, MapCanvas.ActualHeight))
        {
            var item = _mapRows[cell.Index];
            if (cell.Width <= 0 || cell.Height <= 0) continue;
            var summary = item.Name + " · " + item.Value + " · " + item.ShareText;
            var tooltip = item.Name + "\n" + item.Value + " · " + item.ShareText +
                (item.FullPath.Length == 0 ? "" : "\n" + item.FullPath);
            var content = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
            var padding = cell.Width >= 100 && cell.Height >= 64 ? 8 : 5;
            var name = new TextBlock { Text = item.Name, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = FontWeights.SemiBold };
            name.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
            var value = new TextBlock { Text = item.Value + " · " + item.ShareText,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
            value.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
            value.SetResourceReference(TextBlock.FontSizeProperty, "FontSizeSmall");
            if (cell.Width >= 42 && cell.Height >= 26) content.Children.Add(name);
            if (cell.Width >= 95 && cell.Height >= 52) content.Children.Add(value);
            FrameworkElement tile;
            if (IsAggregate(item))
            {
                var border = new Border { Child = content, Padding = new Thickness(padding),
                    BorderThickness = new Thickness(1) };
                border.SetResourceReference(Border.BackgroundProperty, "SurfaceMutedBrush");
                border.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
                AutomationProperties.SetName(border, summary);
                tile = border;
            }
            else
            {
                var button = new Button { Content = content, Tag = item, MinWidth = 0, MinHeight = 0,
                    Padding = new Thickness(padding), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Top, ClipToBounds = true, BorderThickness = new Thickness(1) };
                button.Style = (Style)FindResource("AnalysisMapTile");
                AutomationProperties.SetName(button, summary);
                AutomationProperties.SetHelpText(button, item.FullPath);
                button.Click += (_, _) =>
                {
                    _mapSelection = item;
                    UpdateMapSelection();
                    UpdateSelection();
                };
                _mapButtons.Add(button);
                tile = button;
            }
            tile.ToolTip = PathTooltip(tooltip);
            tile.ClipToBounds = true;
            var gap = Math.Min(1d, Math.Min(cell.Width, cell.Height) / 4);
            tile.Width = Math.Max(0, cell.Width - 2 * gap);
            tile.Height = Math.Max(0, cell.Height - 2 * gap);
            Canvas.SetLeft(tile, cell.X + gap);
            Canvas.SetTop(tile, cell.Y + gap);
            MapCanvas.Children.Add(tile);
        }
        UpdateMapSelection();
    }

    private void UpdateMapSelection()
    {
        for (var index = 0; index < _mapButtons.Count; index++)
        {
            var button = _mapButtons[index];
            var selected = ReferenceEquals(button.Tag, _mapSelection);
            // Three restrained tints differentiate neighboring groups; area alone encodes the metric.
            var fill = button.Tag is DistributionRow { IsRootObjects: true }
                ? "SidebarBackgroundBrush"
                : (index % 3) switch
                {
                    0 => "AnalysisMapBlue1Brush",
                    1 => "AnalysisMapBlue2Brush",
                    _ => "AnalysisMapBlue3Brush"
                };
            button.SetResourceReference(Control.BorderBrushProperty, selected ? "FocusBorderBrush" : "BorderBrush");
            button.SetResourceReference(Control.BackgroundProperty, selected ? "SelectedBrush" : fill);
            button.BorderThickness = new Thickness(selected ? 2 : 1);
            AutomationProperties.SetItemStatus(button, selected ? Texts["Analysis_Selected"] : "");
        }
    }

    private void UpdateControls()
    {
        if (_closed) return;
        var running = _operation is not null;
        var valid = _invalidatedKey is null;
        var ready = ShowReadyState;
        UpdateViewVisibility(ready);
        ScanButton.Content = Texts[_result is null && _session.Status == AnalysisStatus.Ready ? "Analysis_Start" : "Analysis_Rescan"];
        ScanButton.Style = (Style)FindResource(_result is null ? "PrimaryButton" : "SecondaryButton");
        ScanButton.Visibility = running || ready ? Visibility.Collapsed : Visibility.Visible;
        StartScanButton.IsEnabled = ScanButton.IsEnabled = valid && !running && !_exporting;
        CopyButton.Visibility = ExportButton.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        ContinueButton.Visibility = !running && _result?.CanContinue == true ? Visibility.Visible : Visibility.Collapsed;
        ContinueButton.IsEnabled = valid && !running && !_exporting && _result?.CanContinue == true;
        StopButton.Visibility = ScanProgress.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        CopyButton.IsEnabled = ExportButton.IsEnabled = valid && !running && !_exporting && _result is not null;
        SizeMetric.IsEnabled = CountMetric.IsEnabled = FilterInput.IsEnabled = valid && !running;
        UpdateClearFilter();
        BackButton.Visibility = _history.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BackButton.IsEnabled = valid && !running && !_exporting && _history.Count > 0;
        StatusText.ToolTip = null;
        if (!valid) StatusText.Text = Texts[_invalidatedKey!];
        else if (running) RenderProgress();
        else if (_errorKey is not null)
            StatusText.Text = Texts[_errorKey] + (_failure is null ? "" : " · " + ExplorerText.FailureTitle(Texts, _failure));
        else if (_result is { } r)
            StatusText.Text = FormatReportStatus(r);
        else StatusText.Text = Texts["Analysis_Ready"];
        if (valid && !running && _cached) StatusText.Text += " · " + Texts["Analysis_Cached"];
        if (valid && !running && _exportStatusKey is not null)
        {
            StatusText.Text += " · " + Texts[_exportStatusKey];
            if (_exportedPath is { } path)
            {
                StatusText.Text += " · " + Path.GetFileName(path);
                StatusText.ToolTip = PathTooltip(StatusText.Text + "\n" + path);
            }
        }
        UpdateSelection();
    }

    private string FormatReportStatus(StorageAnalysisResult r) =>
        string.Format(Texts[r.Status switch
        {
            AnalysisStatus.Completed => "Analysis_Completed",
            AnalysisStatus.LimitReached when r.CanContinue => "Analysis_LimitedContinue",
            AnalysisStatus.LimitReached => "Analysis_Limited",
            AnalysisStatus.Cancelled => "Analysis_Cancelled",
            _ => "Analysis_FailedReport"
        }], RequestText(r.ListRequests), r.FinishedAt.ToLocalTime(), DurationText(r.FinishedAt - r.StartedAt));

    // Cached/partial reports, automatic scans and failed scans retain the existing result/status view.
    internal static bool ShouldShowReadyState(AnalysisStatus status, bool hasResult, bool running,
        bool autoScanPending, bool hasError) =>
        status == AnalysisStatus.Ready && !hasResult && !running && !autoScanPending && !hasError;

    private bool ShowReadyState => _invalidatedKey is null && ShouldShowReadyState(_session.Status, _result is not null,
        _operation is not null, _startImmediately && !IsLoaded, _errorKey is not null);

    private void UpdateViewVisibility(bool ready)
    {
        ReadyPanel.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        TotalsPanel.Visibility = ToolbarPanel.Visibility = StatusPanel.Visibility =
            ready ? Visibility.Collapsed : Visibility.Visible;
        OverviewPanel.Visibility = !ready && _mode == ViewMode.Overview ? Visibility.Visible : Visibility.Collapsed;
        MapPanel.Visibility = !ready && _mode == ViewMode.Map ? Visibility.Visible : Visibility.Collapsed;
        BreakdownPanel.Visibility = !ready && _mode == ViewMode.Breakdown ? Visibility.Visible : Visibility.Collapsed;
        LargestPanel.Visibility = !ready && _mode == ViewMode.Largest ? Visibility.Visible : Visibility.Collapsed;
        FilterPanel.Visibility = _mode is ViewMode.Overview or ViewMode.Largest ? Visibility.Visible : Visibility.Collapsed;
        MetricButtons.Visibility = _mode == ViewMode.Largest ? Visibility.Collapsed : Visibility.Visible;
        SelectionActions.Visibility = !ready && _mode != ViewMode.Breakdown ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetMode(ViewMode mode)
    {
        _mode = mode;
        UpdateFilterPrompt();
        UpdateViewVisibility(ShowReadyState);
        UpdateChoiceStyles();
        if (mode == ViewMode.Map) RenderMap();
        UpdateSelection();
    }

    private void UpdateChoiceStyles()
    {
        void StyleChoice(Button button, bool active)
        {
            button.Style = (Style)FindResource(active ? "AnalysisChoiceSelected" : "AnalysisChoice");
            AutomationProperties.SetItemStatus(button, active ? Texts["Analysis_Selected"] : "");
        }

        StyleChoice(OverviewTab, _mode == ViewMode.Overview);
        StyleChoice(MapTab, _mode == ViewMode.Map);
        StyleChoice(BreakdownTab, _mode == ViewMode.Breakdown);
        StyleChoice(LargestTab, _mode == ViewMode.Largest);
        StyleChoice(SizeMetric, !_byCount);
        StyleChoice(CountMetric, _byCount);
    }

    private void Overview_Click(object sender, RoutedEventArgs args) => SetMode(ViewMode.Overview);
    private void Map_Click(object sender, RoutedEventArgs args) => SetMode(ViewMode.Map);
    private void Breakdown_Click(object sender, RoutedEventArgs args) => SetMode(ViewMode.Breakdown);
    private void Largest_Click(object sender, RoutedEventArgs args) => SetMode(ViewMode.Largest);
    private void SizeMetric_Click(object sender, RoutedEventArgs args) { if (!_byCount) return; _byCount = false; RenderResult(preserveSelection: true); SetMode(_mode); }
    private void CountMetric_Click(object sender, RoutedEventArgs args) { if (_byCount) return; _byCount = true; RenderResult(preserveSelection: true); SetMode(_mode); }

    private void SelectionChanged(object sender, SelectionChangedEventArgs args) => UpdateSelection();
    private DistributionRow? SelectedFolder() => _mode switch
    {
        ViewMode.Overview => FolderGrid.SelectedItem as DistributionRow,
        ViewMode.Map => _mapSelection,
        _ => null
    };
    private (string Key, bool File)? Selection() => _mode == ViewMode.Largest
        ? LargestGrid.SelectedItem is FileRow f ? (f.Key, true) : null
        : SelectedFolder() is { } d ? (d.Prefix, false) : null;

    private void UpdateSelection()
    {
        if (OpenButton is null || CopyPathButton is null || AnalyzeFolderButton is null || SelectionSummary is null) return;
        var folder = SelectedFolder();
        var file = _mode == ViewMode.Largest ? LargestGrid.SelectedItem as FileRow : null;
        var selected = Selection();
        var idle = _invalidatedKey is null && _operation is null && !_exporting;
        OpenButton.IsEnabled = CopyPathButton.IsEnabled = idle && selected is not null;
        var canAnalyze = folder is { IsRootObjects: false } && folder.Prefix != _session.Prefix && !IsAggregate(folder);
        AnalyzeFolderButton.Visibility = canAnalyze || (selected is null && (_mode is ViewMode.Overview or ViewMode.Map))
            ? Visibility.Visible : Visibility.Collapsed;
        AnalyzeFolderButton.IsEnabled = idle && canAnalyze;

        SelectionSummary.Visibility = selected is null ? Visibility.Collapsed : Visibility.Visible;
        SelectionPrompt.Visibility = selected is null ? Visibility.Visible : Visibility.Collapsed;
        if (selected is null)
        {
            SelectionPrompt.Text = Texts[_mode switch
            {
                ViewMode.Map => "Analysis_MapSelect",
                ViewMode.Largest => "Analysis_SelectFile",
                _ => "Analysis_SelectFolder"
            }];
            SelectionPrompt.ToolTip = SelectionPrompt.Text;
            SelectionGlyph.DataContext = null;
            SelectionName.Text = SelectionDetails.Text = "";
            SelectionName.ToolTip = SelectionDetails.ToolTip = null;
            return;
        }

        SelectionGlyph.DataContext = (object?)file ?? folder;
        SelectionName.Text = file?.Key ?? folder!.Name;
        SelectionDetails.Text = file is not null
            ? file.Size + " · " + file.Modified
            : Texts[_byCount ? "Analysis_ByCount" : "Analysis_BySize"] + ": " + folder!.Value + " · " + folder.ShareText;
        SelectionName.ToolTip = PathTooltip(ObjectLayout.ObjectUri(_session.Bucket, selected.Value.Key));
        SelectionDetails.ToolTip = SelectionDetails.Text;
    }

    private static ToolTip PathTooltip(string text) => new()
    {
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 480 }
    };

    private void Open_Click(object sender, RoutedEventArgs args) => OpenSelected();
    private void OpenSelected()
    {
        if (!OpenButton.IsEnabled || Selection() is not { } selected) return;
        if (_openLocation(selected.Key, selected.File) is { } errorKey)
        {
            ShowNotice(errorKey);
            return;
        }
        WindowState = WindowState.Minimized;
        Owner?.Activate();
    }

    private static bool IsRowSource(object? originalSource)
    {
        if (originalSource is not DependencyObject source) return false;
        for (var node = source; node is Visual; node = VisualTreeHelper.GetParent(node))
        {
            if (node is DataGridRow) return true;
            if (node is DataGrid) break;
        }
        return false;
    }
    private void Folder_DoubleClick(object sender, MouseButtonEventArgs args)
    { if (IsRowSource(args.OriginalSource)) OpenSelected(); }
    private void File_DoubleClick(object sender, MouseButtonEventArgs args)
    { if (IsRowSource(args.OriginalSource)) OpenSelected(); }

    private void CopyPath_Click(object sender, RoutedEventArgs args)
    { if (CopyPathButton.IsEnabled && Selection() is { } selected) _copy(ObjectLayout.ObjectUri(_session.Bucket, selected.Key)); }

    private async void AnalyzeFolder_Click(object sender, RoutedEventArgs args)
    {
        if (!AnalyzeFolderButton.IsEnabled || SelectedFolder() is not { } row) return;
        _history.Push(_session.Prefix);
        ChangeScope(row.Prefix);
        if (_result is null) await ScanAsync(startOver: false);
    }

    private void Back_Click(object sender, RoutedEventArgs args)
    {
        if (!BackButton.IsEnabled || _history.Count == 0) return;
        ChangeScope(_history.Pop());
        // An expired parent report requires an explicit scan instead of hidden requests.
    }

    private void ChangeScope(string prefix)
    {
        _session = _explorer.CreateStorageAnalysis(_connection, _session.Bucket, prefix);
        _result = Cache.Find(_connection, _session.Bucket, _session.Prefix, DateTimeOffset.UtcNow);
        _cached = _result is not null;
        _progress = null;
        _errorKey = null;
        _exportStatusKey = null;
        _exportedPath = null;
        _failure = null;
        FilterInput.Clear();
        ScopeText.Text = ObjectLayout.ObjectUri(_session.Bucket, _session.Prefix);
        ScopeText.ToolTip = PathTooltip(ScopeText.Text);
        RenderResult();
        UpdateControls();
    }

    private void Copy_Click(object sender, RoutedEventArgs args)
    {
        if (!CopyButton.IsEnabled || _result is not { } r) return;
        _copy(string.Join(Environment.NewLine, ConnectionName, ObjectLayout.ObjectUri(r.Bucket, r.Prefix),
            Texts["FolderProperties_TotalSize"] + ": " + ExplorerText.FormatBytes(r.SizeBytes),
            Texts["FolderProperties_Files"] + ": " + r.Files.ToString("N0"),
            Texts["Analysis_TopLevelFolders"] + ": " + r.TopLevelFolders.ToString("N0"),
            FormatReportStatus(r) + (_cached ? " · " + Texts["Analysis_Cached"] : ""), Texts["FolderProperties_Hint"]));
    }

    private async void Export_Click(object sender, RoutedEventArgs args) => await ExportAsync(() =>
    {
        var dialog = new SaveFileDialog
        {
            Title = Texts["Analysis_Export"], Filter = Texts["Analysis_JsonFilter"] + "|" + Texts["Analysis_CsvFilter"],
            AddExtension = true, FileName = _result is { } report
                ? StorageAnalysisReportFile.DefaultName(report.Bucket, report.Prefix, report.FinishedAt) : "storage-analysis"
        };
        return dialog.ShowDialog(this) == true ? (dialog.FileName, dialog.FilterIndex == 2) : null;
    });

    internal async Task ExportAsync(Func<(string FileName, bool Csv)?> chooseFile)
    {
        if (!ExportButton.IsEnabled || _result is not { } r) return;
        _exporting = true;
        _exportStatusKey = null;
        _exportedPath = null;
        UpdateControls();
        try
        {
            if (chooseFile() is not { } target || _closed || _invalidatedKey is not null) return;
            await Task.Run(() => StorageAnalysisReportFile.WriteAtomic(target.FileName, stream =>
            {
                if (target.Csv)
                {
                    using var writer = new StreamWriter(stream, new UTF8Encoding(true), 1024, leaveOpen: true);
                    StorageAnalysisCsv.Write(writer, r);
                }
                else
                {
                    JsonSerializer.Serialize(stream, r,
                        new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
                }
            }));
            _exportedPath = Path.GetFullPath(target.FileName);
            _exportStatusKey = "Analysis_Exported";
        }
        catch (Exception)
        {
            _exportStatusKey = "Analysis_ExportFailed";
        }
        finally
        {
            _exporting = false;
            if (!_closed) UpdateControls();
        }
    }
}
