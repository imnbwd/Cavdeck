using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using Cavdeck.App.Controls;
using Cavdeck.App.Features.Diagnostics;
using Cavdeck.App.Localization;
using Cavdeck.Domain.Storage;

namespace Cavdeck.App.Features.Explorer;

public partial class ObjectPropertiesView : UserControl, IDisposable
{
    private readonly DialogService _dialogs;
    private readonly Func<CancellationToken, Task<ObjectMetadataSnapshot>> _read;
    private readonly Func<ObjectMetadataSnapshot, ObjectMetadataValues, CancellationToken, Task<ObjectMetadataSnapshot>> _update;
    private readonly Action<string> _copy;
    private readonly CancellationTokenSource _lifetime = new();
    private ObjectMetadataSnapshot? _snapshot;
    private bool _started, _busy, _disposed, _metadata;
    private bool _stale;
    private string? _loadError;

    public LocalizationService Texts { get; }
    public string ObjectName { get; }
    public string ConnectionName { get; }
    public ObjectFileKind FileKind => ObjectFileKinds.Classify(ObjectName, false);
    public FileIconKind IconKind => FileIconKinds.Classify(ObjectName, false);
    public bool WriteAttempted { get; private set; }

    public ObjectPropertiesView(LocalizationService texts, DialogService dialogs, string name, string connection,
        Func<CancellationToken, Task<ObjectMetadataSnapshot>> read,
        Func<ObjectMetadataSnapshot, ObjectMetadataValues, CancellationToken, Task<ObjectMetadataSnapshot>> update,
        Action<string> copy)
    {
        Texts = texts; _dialogs = dialogs; ObjectName = name; ConnectionName = connection;
        _read = read; _update = update; _copy = copy;
        InitializeComponent();
        DataContext = this;
        PreviewKeyDown += async (_, e) => { if (e.Key == Key.F5) { e.Handled = true; await ReloadAsync(); } };
        Loaded += async (_, _) => { if (!_started) { _started = true; await ReloadAsync(); } };
    }

    private async void Reload_Click(object sender, RoutedEventArgs e) => await ReloadAsync();
    private void General_Click(object sender, RoutedEventArgs e) { _metadata = false; FactsScroll.ScrollToTop(); Render(); }
    private void Metadata_Click(object sender, RoutedEventArgs e) { _metadata = true; FactsScroll.ScrollToTop(); Render(); }

    private async Task ReloadAsync()
    {
        if (_busy || _disposed) return;
        _busy = true; ReloadButton.IsEnabled = false;
        LoadingBar.Visibility = Visibility.Visible; ActionsBar.Visibility = Visibility.Collapsed;
        _loadError = null;
        _stale = true;
        EditButton.IsEnabled = false;
        SetStatus(Texts["Explorer_Loading"]);
        try
        {
            var result = await _read(_lifetime.Token);
            if (!_disposed) { _snapshot = result; _stale = false; }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            DiagnosticLog.Current.Queue("object-metadata", ex);
            if (!_disposed) { _loadError = Error(ex); SetStatus(_loadError); }
        }
        finally
        {
            _busy = false;
            if (!_disposed) { LoadingBar.Visibility = Visibility.Collapsed; ReloadButton.IsEnabled = true; if (_snapshot is not null) Render(); }
        }
    }

    private void Render()
    {
        GeneralButton.Style = (Style)FindResource(_metadata ? "GhostButton" : "SecondaryButton");
        MetadataButton.Style = (Style)FindResource(_metadata ? "SecondaryButton" : "GhostButton");
        if (_snapshot is not { } value) return;
        Facts.Children.Clear();
        if (!_metadata)
        {
            AddHeading(Texts["Metadata_BasicInfo"]);
            var pairs = GeneralFacts(value).ToArray();
            foreach (var pair in pairs.Take(5)) AddFact(pair.Key, pair.Value);
            AddHeading(Texts["Metadata_StorageInfo"]);
            foreach (var pair in pairs.Skip(5)) AddFact(pair.Key, pair.Value);
        }
        else
        {
            AddHeading(Texts["Metadata_Http"]);
            foreach (var pair in MetadataFields.Headers(value.Values.Http)) AddFact(pair.Key, pair.Value);
            AddHeading(Texts["Metadata_Custom"]);
            if (value.Values.Custom.Count == 0) Facts.Children.Add(Muted(Texts["Metadata_Empty"]));
            foreach (var pair in value.Values.Custom.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
                AddFact(pair.Key, pair.Value);
        }
        SetStatus(_busy ? Texts["Explorer_Loading"] : _loadError is not null
            ? _loadError + " " + Texts["Metadata_Stale"]
            : _metadata && value.EditBlock != MetadataEditBlock.None
                ? Texts["Metadata_Block_" + value.EditBlock] : "");
        CopyButton.Content = Texts[_metadata ? "Metadata_CopyValues" : "Metadata_Copy"];
        ActionsBar.Visibility = Visibility.Visible;
        EditButton.Visibility = _metadata ? Visibility.Visible : Visibility.Collapsed;
        EditButton.IsEnabled = !_busy && !_stale && value.EditBlock == MetadataEditBlock.None;
        EditButton.ToolTip = value.EditBlock != MetadataEditBlock.None ? Texts["Metadata_Block_" + value.EditBlock] : null;
        ToolTipService.SetShowOnDisabled(EditButton, true);
    }

    private IEnumerable<KeyValuePair<string, string?>> GeneralFacts(ObjectMetadataSnapshot value)
    {
        yield return new(Texts["Explorer_Name"], ObjectName);
        yield return new(Texts["Explorer_DetailsBucket"], value.Head.Bucket);
        yield return new(Texts["Explorer_ObjectKey"], value.Head.Key);
        yield return new(Texts["Explorer_Size"], ExplorerText.FormatBytes(value.Head.SizeBytes) +
            " (" + string.Format(Texts["FolderProperties_Bytes"], value.Head.SizeBytes) + ")");
        yield return new(Texts["Explorer_Modified"], value.LastModified?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
        yield return new("ETag", value.Head.ETag);
        if (value.StorageClass is not null) yield return new(Texts["Metadata_StorageClass"], value.StorageClass);
        if (value.Encryption is not null) yield return new(Texts["Metadata_Encryption"], value.Encryption);
        if (value.VersionId is not null) yield return new(Texts["Metadata_Version"], value.VersionId);
        if (value.WebsiteRedirect is not null) yield return new("Website Redirect", value.WebsiteRedirect);
        yield return new("S3 URI", ObjectLayout.ObjectUri(value.Head.Bucket, value.Head.Key));
    }

    private static TextBlock Muted(string value)
    {
        var text = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        return text;
    }

    private void AddHeading(string title) => Facts.Children.Add(new TextBlock
        { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 8) });

    private void SetStatus(string? message)
    {
        StatusText.Text = message ?? "";
        StatusText.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AddFact(string key, string? value) =>
        Facts.Children.Add(new PropertyFactRow(key, value, Texts["Metadata_NotSet"],
            Texts["Metadata_EmptyValue"], Texts["Metadata_WhitespaceValue"], Texts["Explorer_Copy"], _copy));

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_snapshot is not { } value) return;
        IEnumerable<KeyValuePair<string, string?>> pairs = _metadata
            ? MetadataFields.Headers(value.Values.Http).Where(p => p.Value is not null).Concat(value.Values.Custom.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p =>
                new KeyValuePair<string, string?>(p.Key, p.Value)))
            : GeneralFacts(value);
        _copy(string.Join(Environment.NewLine, pairs.Where(p => p.Value is not null).Select(p => p.Key + ": " + p.Value)));
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _stale || _snapshot is not { EditBlock: MetadataEditBlock.None } original) return;
        var editor = new ObjectMetadataEditor(Texts, original);
        ObjectMetadataSnapshot? updated = null;
        _dialogs.ShowWithAsyncValidation(new DialogRequest
        {
            Title = Texts["Metadata_Edit"], Message = Texts["Metadata_SaveWarning"],
            Layout = new DialogLayout(640, 680), ExplicitSubmit = true,
            Content = editor, PrimaryText = Texts["Metadata_Save"], SecondaryText = Texts["Dialog_Cancel"],
            ConfirmDismiss = () => !editor.IsSaving && (!editor.IsDirty || _dialogs.Show(null, new DialogRequest
            {
                Title = Texts["Metadata_Discard"], Message = Texts["Metadata_DiscardMessage"],
                PrimaryText = Texts["Metadata_Discard"], SecondaryText = Texts["Dialog_Cancel"]
            }) == true)
        }, async token =>
        {
            if (!editor.TryBuild(out var desired) || !editor.CanSubmit) return false;
            editor.SetSaving(true);
            try
            {
                WriteAttempted = true;
                updated = await _update(original, desired!, token);
                return true;
            }
            catch (Exception ex)
            {
                DiagnosticLog.Current.Queue("object-metadata", ex);
                editor.ShowError(Error(ex), ex is StorageException storage &&
                    (storage.Failure.Kind is StorageFailureKind.PreconditionFailed or StorageFailureKind.Unknown or StorageFailureKind.Network ||
                     storage.Failure.ErrorCode == "ObjectLockedByBucketPolicy"));
                return false;
            }
            finally { editor.SetSaving(false); }
        }, _lifetime.Token);
        if (updated is not null)
        {
            _snapshot = updated; Render(); SetStatus(Texts["Metadata_Saved"]);
        }
        else if (WriteAttempted)
        {
            // A timeout can leave the result unknown. Re-read instead of permitting a blind retry.
            _ = ReloadAsync();
        }
    }

    private string Error(Exception ex) => ex is StorageException storage
        ? storage.Failure.Kind == StorageFailureKind.PreconditionFailed ? Texts["Metadata_Conflict"]
            : storage.Failure.ErrorCode == "MetadataVerificationFailed" ? Texts["Metadata_VerifyFailed"]
            : storage.Failure.ErrorCode == "ObjectLockedByBucketPolicy" ? Texts["Metadata_BucketPolicyBlocked"]
            : ExplorerText.FailureTitle(Texts, storage.Failure)
        : Texts["Metadata_Failed"];

    public void Dispose()
    {
        _disposed = true; _lifetime.Cancel(); _lifetime.Dispose();
    }
}
