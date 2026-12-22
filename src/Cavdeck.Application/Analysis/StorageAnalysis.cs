using System.Diagnostics;
using System.Text.Json.Serialization;
using Cavdeck.Domain.Storage;

namespace Cavdeck.Application.Analysis;

[JsonConverter(typeof(JsonStringEnumConverter<AnalysisStatus>))]
public enum AnalysisStatus { Ready, Scanning, Completed, LimitReached, Cancelled, Failed }
[JsonConverter(typeof(JsonStringEnumConverter<AnalysisFileType>))]
public enum AnalysisFileType { Image, Video, Audio, Document, Archive, CodeAndData, Other }
public sealed record FolderUsage(string Prefix, long SizeBytes, long Files, bool IsRootObjects);
public sealed record FileTypeUsage(AnalysisFileType Type, long SizeBytes, long Files);
public sealed record LargeObject(string Key, long SizeBytes, DateTimeOffset LastModified);
public sealed record StorageAnalysisProgress(long SizeBytes, long Files, int TopLevelFolders, long ListRequests);
public sealed record StorageAnalysisResult(string Bucket, string Prefix, long SizeBytes, long Files,
    int TopLevelFolders, IReadOnlyList<FolderUsage> Folders, IReadOnlyList<FileTypeUsage> FileTypes,
    IReadOnlyList<LargeObject> LargestFiles, long ListRequests, DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt, AnalysisStatus Status, bool CanContinue)
{
    public IReadOnlyList<SizeRangeUsage> SizeRanges { get; init; } = [];
    public IReadOnlyList<AgeRangeUsage> AgeRanges { get; init; } = [];
}

/// <summary>
/// A read-only, in-memory analysis of one exact S3 prefix. No object bodies or per-object HEAD
/// requests. One caller scans a session at a time; continuation is valid only in that session.
/// </summary>
public sealed class StorageAnalysisSession
{
    public const int PageSize = 1000;
    public const int RequestsPerSegment = 1000;
    public const int MaxFolders = 100_000;
    public const int MaxRequests = 100_000;
    public const int LargestLimit = 100;
    private static readonly TimeSpan SegmentDuration = TimeSpan.FromMinutes(5);

    private readonly Dictionary<string, (long Bytes, long Files)> _folders = new(StringComparer.Ordinal);
    private readonly Dictionary<AnalysisFileType, (long Bytes, long Files)> _types = [];
    private readonly PriorityQueue<LargeObject, (long Bytes, string Key)> _largest =
        new(Comparer<(long Bytes, string Key)>.Create((a, b) =>
            a.Bytes != b.Bytes ? a.Bytes.CompareTo(b.Bytes) : StringComparer.Ordinal.Compare(b.Key, a.Key)));
    private readonly StorageAnalysisBreakdown _breakdown = new();
    private readonly HashSet<string> _seenTokens = new(StringComparer.Ordinal);
    private (long Bytes, long Files) _direct;
    private long _bytes, _files, _requests;
    private string? _cursor;
    private int _running;
    private bool _canContinue = true;

    internal StorageAnalysisSession(StorageConnection connection, string bucket, string requestedPrefix)
    {
        Connection = connection;
        Bucket = bucket;
        Prefix = requestedPrefix.Length == 0 ? connection.KeyPrefix ?? "" : requestedPrefix;
        ObjectAccess.Ensure(connection, Bucket, Prefix, write: false);
    }

    internal StorageConnection Connection { get; }
    public string Bucket { get; }
    public string Prefix { get; }
    public AnalysisStatus Status { get; private set; } = AnalysisStatus.Ready;
    public bool CanContinue => _canContinue && Status is AnalysisStatus.Ready or AnalysisStatus.LimitReached;
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset FinishedAt { get; private set; }

    private StorageAnalysisProgress Progress() => new(_bytes, _files, _folders.Count, _requests);

    // Call after a segment has completed, not concurrently with aggregation.
    public StorageAnalysisResult Result()
    {
        if (Status == AnalysisStatus.Scanning)
            throw new InvalidOperationException("Analysis is still running.");
        var folders = _folders.Select(p => new FolderUsage(p.Key, p.Value.Bytes, p.Value.Files, false))
            .Append(new FolderUsage(Prefix, _direct.Bytes, _direct.Files, true))
            .Where(f => !f.IsRootObjects || f.Files > 0)
            .OrderByDescending(f => f.SizeBytes).ThenBy(f => f.Prefix, StringComparer.Ordinal).ToArray();
        var types = _types.Select(p => new FileTypeUsage(p.Key, p.Value.Bytes, p.Value.Files))
            .OrderByDescending(t => t.SizeBytes).ThenBy(t => t.Type).ToArray();
        var largest = _largest.UnorderedItems.Select(p => p.Element)
            .OrderByDescending(o => o.SizeBytes).ThenBy(o => o.Key, StringComparer.Ordinal).ToArray();
        return new(Bucket, Prefix, _bytes, _files, _folders.Count, folders, types, largest,
            _requests, StartedAt, FinishedAt, Status, CanContinue)
        { SizeRanges = _breakdown.Sizes(), AgeRanges = _breakdown.Ages() };
    }

    internal async Task<StorageAnalysisResult> ScanAsync(
        Func<string?, CancellationToken, Task<PrefixPage>> listPage,
        Action<StorageAnalysisProgress>? progress, CancellationToken token,
        int requestBudget = RequestsPerSegment)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            throw new InvalidOperationException("Analysis is already running.");
        try
        {
            if (!CanContinue)
                throw new InvalidOperationException("Start a new analysis to scan again.");
            if (Status == AnalysisStatus.Ready) StartedAt = DateTimeOffset.UtcNow;
            Status = AnalysisStatus.Scanning;
            var elapsed = Stopwatch.StartNew();
            var segmentRequests = 0;
            do
            {
                token.ThrowIfCancellationRequested();
                var page = await listPage(_cursor, token).ConfigureAwait(false);
                _requests++;
                segmentRequests++;
                token.ThrowIfCancellationRequested();

                // Validate the entire page before adding any of it. An invalid or repeated
                // continuation must never inflate a completed analysis.
                if (page.CommonPrefixes.Count != 0 || page.Objects.Count > PageSize ||
                    page.Objects.Any(o => o.Bucket != Bucket || string.IsNullOrEmpty(o.Key) ||
                        !o.Key.StartsWith(Prefix, StringComparison.Ordinal) || o.SizeBytes < 0))
                    throw new InvalidOperationException("Invalid recursive listing response.");
                var next = string.IsNullOrEmpty(page.ContinuationToken) ? null : page.ContinuationToken;
                if (next is not null && !_seenTokens.Add(next))
                    throw new InvalidOperationException("The storage provider repeated a continuation token.");

                var newFolders = new HashSet<string>(StringComparer.Ordinal);
                long pageBytes = 0, pageFiles = 0;
                foreach (var item in page.Objects)
                {
                    var folder = ImmediateFolder(item.Key);
                    if (folder is not null && !_folders.ContainsKey(folder)) newFolders.Add(folder);
                    if (IsFolderMarker(item)) continue;
                    checked { pageBytes += item.SizeBytes; pageFiles++; }
                }
                // Bound the number of retained groups. Do not misrepresent truncated data.
                if (_folders.Count + newFolders.Count > MaxFolders)
                {
                    _canContinue = false;
                    Status = AnalysisStatus.LimitReached;
                    break;
                }
                checked { _ = _bytes + pageBytes; _ = _files + pageFiles; }

                foreach (var item in page.Objects) Add(item);
                _cursor = next;
                progress?.Invoke(Progress());
                if (_cursor is null)
                {
                    _canContinue = false;
                    Status = AnalysisStatus.Completed;
                    break;
                }
                if (_requests >= MaxRequests)
                {
                    _canContinue = false;
                    Status = AnalysisStatus.LimitReached;
                    break;
                }
                if (segmentRequests >= requestBudget || elapsed.Elapsed >= SegmentDuration)
                {
                    Status = AnalysisStatus.LimitReached;
                    break;
                }
            } while (true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _canContinue = false;
            Status = AnalysisStatus.Cancelled;
            throw;
        }
        catch
        {
            if (Status == AnalysisStatus.Scanning)
            {
                _canContinue = false;
                Status = AnalysisStatus.Failed;
            }
            throw;
        }
        finally
        {
            FinishedAt = DateTimeOffset.UtcNow;
            Volatile.Write(ref _running, 0);
        }
        return Result();
    }

    private string? ImmediateFolder(string key)
    {
        var slash = key.IndexOf('/', Prefix.Length);
        return slash < 0 ? null : key[..(slash + 1)];
    }

    private static bool IsFolderMarker(StorageObject item) => item.SizeBytes == 0 && item.Key.EndsWith('/');

    private void Add(StorageObject item)
    {
        var folder = ImmediateFolder(item.Key);
        if (folder is not null) _folders.TryAdd(folder, default);
        if (IsFolderMarker(item)) return;
        _bytes += item.SizeBytes;
        _files++;
        if (folder is null) _direct = (_direct.Bytes + item.SizeBytes, _direct.Files + 1);
        else
        {
            var old = _folders[folder];
            _folders[folder] = (old.Bytes + item.SizeBytes, old.Files + 1);
        }
        _breakdown.Add(item.SizeBytes, item.LastModified, StartedAt);
        var type = Classify(item.Key);
        var previous = _types.GetValueOrDefault(type);
        _types[type] = (previous.Bytes + item.SizeBytes, previous.Files + 1);
        var value = new LargeObject(item.Key, item.SizeBytes, item.LastModified);
        var priority = (item.SizeBytes, item.Key);
        if (_largest.Count < LargestLimit) _largest.Enqueue(value, priority);
        else _largest.EnqueueDequeue(value, priority);
    }

    private static AnalysisFileType Classify(string key) =>
        ObjectFileKinds.Classify(ObjectLayout.DisplayName(key), folder: false) switch
        {
            ObjectFileKind.Image => AnalysisFileType.Image,
            ObjectFileKind.Video => AnalysisFileType.Video,
            ObjectFileKind.Audio => AnalysisFileType.Audio,
            ObjectFileKind.Archive => AnalysisFileType.Archive,
            ObjectFileKind.Document or ObjectFileKind.Pdf or ObjectFileKind.Text or
                ObjectFileKind.Spreadsheet or ObjectFileKind.Presentation => AnalysisFileType.Document,
            ObjectFileKind.Code or ObjectFileKind.Data => AnalysisFileType.CodeAndData,
            _ => AnalysisFileType.Other
        };
}
