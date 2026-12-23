using Cavdeck.App.Controls;
using Cavdeck.Domain.Storage;
using Cavdeck.App.Features.StorageAnalysis;

namespace Cavdeck.App.Features.Explorer;

public sealed partial class ExplorerViewModel
{
    private bool CanShowFolderProperties(object? parameter) =>
        !_disposed && !_busy && _connection is not null &&
        (parameter is BucketRow row ? ShowBuckets && BucketRows.Contains(row)
            : ShowObjects && (parameter is string scope && scope == "Current" || _selected.Count > 0));

    private void ShowFolderProperties(object? parameter)
    {
        if (!CanShowFolderProperties(parameter) || _connection is not { } connection)
            return;

        var bucket = parameter is BucketRow row ? row.Name : _bucket!;
        var current = parameter is BucketRow || parameter is string scope && scope == "Current";
        var prefix = parameter is BucketRow ? ObjectLayout.RootPrefix(connection) : _prefix;
        ObjectEntry[] entries = current
            ? [new ObjectEntry(ObjectEntryKind.Folder, prefix.Length == 0 ? bucket : ObjectLayout.DisplayName(prefix),
                prefix, 0, null, null)]
            : _selected.Select(item => item.Entry).ToArray();
        var title = entries.Length == 1 ? entries[0].Name
            : string.Format(_texts["Explorer_StatusSelected"], entries.Length);
        var location = ObjectLayout.ObjectUri(bucket, entries.Length == 1 ? entries[0].Key : _prefix);

        if (entries is [{ Kind: ObjectEntryKind.File } file])
        {
            using var properties = new ObjectPropertiesView(_texts, _dialogs, title, connection.Name,
                token => _explorer.ReadObjectMetadataAsync(connection, bucket, file.Key, token),
                (expected, desired, token) => _explorer.UpdateObjectMetadataAsync(connection, expected, desired, token),
                CopyDetailValue);
            _dialogs.Show(null, new DialogRequest
            {
                Title = _texts["FolderProperties_Title"], Content = properties,
                Layout = new DialogLayout(620, 610, ScrollContent: false),
                PrimaryText = _texts["Dialog_Close"]
            });
            if (properties.WriteAttempted)
            {
                _clipboard.PublishStorageChanged(this, connection.Id, bucket);
                if (!_disposed && _connection?.Id == connection.Id && _bucket == bucket)
                    RunUiOperation(() => RefreshAsync());
            }
            return;
        }

        var confirmBeforeScan = parameter is BucketRow ||
            parameter is string currentScope && currentScope == "Current" &&
            string.Equals(prefix, ObjectLayout.RootPrefix(connection), StringComparison.Ordinal);
        using var content = new FolderPropertiesView(_texts, title, connection.Name, location,
            (progress, token) => _explorer.GetFolderPropertiesAsync(connection, bucket, entries, progress, token),
            CopyDetailValue, confirmBeforeScan, canAnalyze: entries is [{ Kind: ObjectEntryKind.Folder }]);
        _dialogs.Show(null, new DialogRequest
        {
            Title = _texts["FolderProperties_Title"],
            Content = content,
            PrimaryText = _texts["Dialog_Close"]
        });
        if (content.AnalyzeRequested && entries is [{ Kind: ObjectEntryKind.Folder } folder])
            OpenStorageAnalyzer(connection, bucket, folder.Key);
    }

    public bool CanAnalyzeSelection => CanAnalyzeStorage(null);

    private bool CanAnalyzeStorage(object? parameter) =>
        !_disposed && !_busy && !_reconnectPending && _connection is not null &&
        (parameter is BucketRow row ? ShowBuckets && BucketRows.Contains(row)
            : ShowObjects && (parameter is string scope && scope == "Current" ||
                _selected.Count == 1 && _selected[0].IsFolder));

    private void ShowStorageAnalyzer(object? parameter)
    {
        if (!CanAnalyzeStorage(parameter) || _connection is not { } connection) return;
        var bucket = parameter is BucketRow row ? row.Name : _bucket!;
        var prefix = parameter is BucketRow ? Root :
            parameter is string scope && scope == "Current" ? _prefix : _selected[0].Entry.Key;
        OpenStorageAnalyzer(connection, bucket, prefix);
    }

    private void OpenStorageAnalyzer(StorageConnection connection, string bucket, string prefix)
    {
        if (_disposed || _reconnectPending || _connection?.Id != connection.Id ||
            new Cavdeck.Application.Connections.ConnectionChange(connection, _connection).RequiresReconnect)
            return;

        // The analysis window may outlive this tab. Capture the shell's navigation
        // handler while the tab is alive rather than looking it up at click time.
        var openNewTab = OpenNewTabRequested;
        var opened = StorageAnalyzerWindow.Open(_texts, _explorer, connection, bucket, prefix,
            confirmRoot: prefix == ObjectLayout.RootPrefix(connection),
            (key, file) =>
            {
                // The analyzer stores exact keys; only navigate those that Explorer can represent.
                var parent = file ? key[..(key.LastIndexOf('/') + 1)] : key;
                try
                {
                    if (ExplorerPath.ParseTarget(new ExplorerPathInput(ObjectLayout.ObjectUri(bucket, key)),
                        bucket, ObjectLayout.RootPrefix(connection), ObjectLayout.RootPrefix(connection),
                        out var parsedBucket, out var target) != ExplorerPathIssue.None ||
                        parsedBucket != bucket || target.Key != key ||
                        ObjectLayout.NormalizePrefix(parent) != parent || file && target.DirectoryOnly)
                    {
                        _toasts.Show(new ToastRequest { Title = _texts["Analysis_Unbrowsable"], Tone = ToastTone.Information });
                        return;
                    }
                    if (openNewTab is null)
                    {
                        _toasts.Show(new ToastRequest { Title = _texts["Analysis_Unbrowsable"], Tone = ToastTone.Information });
                        return;
                    }
                    openNewTab(this, new ExplorerPlace(connection, bucket, parent, false)
                    { ObjectKey = file ? key : null, RequireExactLocation = true });
                }
                catch (Exception exception)
                {
                    Surface(exception, keepList: true);
                }
            }, CopyDetailValue);
        if (!opened)
            _dialogs.Show(null, new DialogRequest
            {
                Title = _texts["Analysis_Title"],
                Message = _texts["Analysis_BusyOtherScope"],
                PrimaryText = _texts["Dialog_Close"]
            });
    }
}
