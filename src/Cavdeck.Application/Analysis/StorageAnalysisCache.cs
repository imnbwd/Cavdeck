using Cavdeck.Application.Connections;
using Cavdeck.Domain.Storage;

namespace Cavdeck.Application.Analysis;

/// <summary>Small, process-local cache of completed scans. Use from the owning UI thread.</summary>
public sealed class StorageAnalysisCache
{
    private const int Capacity = 4;
    private const int MaxGroupsPerReport = 10_000;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private sealed record Entry(StorageConnection Connection, StorageAnalysisResult Result);
    private readonly List<Entry> _entries = [];

    public StorageAnalysisResult? Find(StorageConnection connection, string bucket, string prefix, DateTimeOffset now)
    {
        Prune(connection, now);
        var index = _entries.FindIndex(e => Matches(e, connection, bucket, prefix));
        if (index == -1) return null;
        var entry = _entries[index];
        _entries.RemoveAt(index);
        _entries.Add(entry);
        return entry.Result;
    }

    public void Store(StorageConnection connection, StorageAnalysisResult result, DateTimeOffset now)
    {
        Prune(connection, now);
        Remove(connection, result.Bucket, result.Prefix);
        if (result.Status != AnalysisStatus.Completed || result.CanContinue ||
            result.Folders.Count > MaxGroupsPerReport || !IsFresh(result, now)) return;
        _entries.Add(new(connection, result));
        if (_entries.Count > Capacity) _entries.RemoveAt(0);
    }

    public void Remove(StorageConnection connection, string bucket, string prefix) =>
        _entries.RemoveAll(e => Matches(e, connection, bucket, prefix));

    public void RemoveConnection(Guid connectionId) =>
        _entries.RemoveAll(e => e.Connection.Id == connectionId);

    private void Prune(StorageConnection connection, DateTimeOffset now) =>
        _entries.RemoveAll(e => !IsFresh(e.Result, now) ||
            (e.Connection.Id == connection.Id && new ConnectionChange(e.Connection, connection).RequiresReconnect));

    private static bool IsFresh(StorageAnalysisResult result, DateTimeOffset now) =>
        result.FinishedAt <= now && now - result.FinishedAt < Lifetime;

    private static bool Matches(Entry e, StorageConnection connection, string bucket, string prefix) =>
        e.Connection.Id == connection.Id && !new ConnectionChange(e.Connection, connection).RequiresReconnect &&
        e.Result.Bucket == bucket && e.Result.Prefix == prefix;
}
