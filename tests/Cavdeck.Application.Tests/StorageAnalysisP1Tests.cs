using System.Globalization;
using Cavdeck.Application.Analysis;
using Cavdeck.Domain.Storage;
using Xunit;

namespace Cavdeck.Application.Tests;

public sealed class StorageAnalysisP1Tests
{
    [Theory]
    [InlineData(0L, AnalysisSizeRange.Under1KiB)]
    [InlineData(1023L, AnalysisSizeRange.Under1KiB)]
    [InlineData(1024L, AnalysisSizeRange.Under1MiB)]
    [InlineData(1048576L, AnalysisSizeRange.Under10MiB)]
    [InlineData(10485760L, AnalysisSizeRange.Under100MiB)]
    [InlineData(104857600L, AnalysisSizeRange.Under1GiB)]
    [InlineData(1073741823L, AnalysisSizeRange.Under1GiB)]
    [InlineData(1073741824L, AnalysisSizeRange.AtLeast1GiB)]
    [InlineData(long.MaxValue, AnalysisSizeRange.AtLeast1GiB)]
    public void Size_ranges_have_exclusive_upper_bounds(long bytes, AnalysisSizeRange expected) =>
        Assert.Equal(expected, StorageAnalysisBreakdown.SizeRange(bytes));

    [Theory]
    [InlineData(0, AnalysisAgeRange.Under7Days)]
    [InlineData(6, AnalysisAgeRange.Under7Days)]
    [InlineData(7, AnalysisAgeRange.Under30Days)]
    [InlineData(30, AnalysisAgeRange.Under90Days)]
    [InlineData(90, AnalysisAgeRange.Under365Days)]
    [InlineData(365, AnalysisAgeRange.AtLeast365Days)]
    [InlineData(-1, AnalysisAgeRange.Unknown)]
    public void Age_ranges_use_scan_start_and_exclusive_upper_bounds(int age, AnalysisAgeRange expected)
    {
        var start = DateTimeOffset.UnixEpoch.AddYears(55);
        Assert.Equal(expected, StorageAnalysisBreakdown.AgeRange(start.AddDays(-age), start));
        Assert.Equal(AnalysisAgeRange.Unknown, StorageAnalysisBreakdown.AgeRange(default, start));
    }

    [Fact]
    public void Breakdown_retains_all_ranges_including_empty_and_counts_zero_byte_files()
    {
        var breakdown = new StorageAnalysisBreakdown();
        var start = DateTimeOffset.UnixEpoch.AddYears(55);
        breakdown.Add(0, start, start);
        breakdown.Add(1024, start.AddDays(-30), start);
        breakdown.Add(100, default, start);
        var sizes = breakdown.Sizes();
        var ages = breakdown.Ages();
        Assert.Equal(6, sizes.Length);
        Assert.Equal(6, ages.Length);
        Assert.Equal(2, sizes.Single(s => s.Range == AnalysisSizeRange.Under1KiB).Files);
        Assert.Equal(1, ages.Single(s => s.Range == AnalysisAgeRange.Unknown).Files);
        Assert.Equal(1124, sizes.Sum(s => s.SizeBytes));
        Assert.Equal(1124, ages.Sum(s => s.SizeBytes));
        Assert.Equal(3, sizes.Sum(s => s.Files));
        Assert.Equal(3, ages.Sum(s => s.Files));
        Assert.Equal(0, sizes.Single(s => s.Range == AnalysisSizeRange.AtLeast1GiB).Files);
    }

    [Fact]
    public void Cache_uses_exact_scope_and_connection_revision_and_never_caches_partial_reports()
    {
        var cache = new StorageAnalysisCache();
        var connection = Connection();
        var now = DateTimeOffset.UnixEpoch.AddYears(55);
        var report = Report("photos/", now);
        cache.Store(connection, report, now);
        Assert.Same(report, cache.Find(connection, "assets", "photos/", now.AddMinutes(4)));
        Assert.Null(cache.Find(connection, "assets", "photos", now));
        Assert.Null(cache.Find(connection, "other", "photos/", now));
        Assert.Null(cache.Find(connection with { Id = Guid.NewGuid() }, "assets", "photos/", now));
        Assert.Null(cache.Find(connection with { Endpoint = "http://127.0.0.1:9001" }, "assets", "photos/", now));
        Assert.Null(cache.Find(connection, "assets", "photos/", now));
        cache.Store(connection, report with { Status = AnalysisStatus.Cancelled }, now);
        Assert.Null(cache.Find(connection, "assets", "photos/", now));
        cache.Store(connection, report, now);
        Assert.Null(cache.Find(connection, "assets", "photos/", now.AddMinutes(5)));
        cache.Store(connection, report, now);
        cache.Remove(connection, "assets", "photos/");
        Assert.Null(cache.Find(connection, "assets", "photos/", now));
    }

    [Fact]
    public void Invalidating_connection_removes_all_its_cached_scopes_but_not_other_connections()
    {
        var cache = new StorageAnalysisCache();
        var connection = Connection();
        var other = Connection();
        var now = DateTimeOffset.UnixEpoch.AddYears(55);
        cache.Store(connection, Report("photos/", now), now);
        cache.Store(connection, Report("videos/", now) with { Bucket = "other" }, now);
        var otherReport = Report("photos/", now);
        cache.Store(other, otherReport, now);

        cache.RemoveConnection(connection.Id);

        Assert.Null(cache.Find(connection, "assets", "photos/", now));
        Assert.Null(cache.Find(connection, "other", "videos/", now));
        Assert.Same(otherReport, cache.Find(other, "assets", "photos/", now));
    }

    [Fact]
    public void Cache_evicts_older_scopes_instead_of_growing_without_bound()
    {
        var cache = new StorageAnalysisCache();
        var connection = Connection();
        var now = DateTimeOffset.UnixEpoch.AddYears(55);
        for (var i = 0; i < 4; i++) cache.Store(connection, Report($"scope{i}/", now), now);
        Assert.NotNull(cache.Find(connection, "assets", "scope0/", now));
        cache.Store(connection, Report("scope4/", now), now);
        Assert.Null(cache.Find(connection, "assets", "scope1/", now));
        Assert.NotNull(cache.Find(connection, "assets", "scope0/", now));
    }

    [Fact]
    public void Cache_does_not_retain_large_reports()
    {
        var cache = new StorageAnalysisCache();
        var connection = Connection();
        var now = DateTimeOffset.UnixEpoch.AddYears(55);
        var report = Report("photos/", now) with
        {
            Folders = Enumerable.Range(0, 10_001).Select(i => new FolderUsage($"photos/{i}/", 1, 1, false)).ToArray()
        };
        cache.Store(connection, report, now);
        Assert.Null(cache.Find(connection, "assets", "photos/", now));
    }

    [Theory]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("a\"b", "\"a\"\"b\"")]
    [InlineData("a\nb", "\"a\nb\"")]
    [InlineData("=SUM(1,2)", "\"'=SUM(1,2)\"")]
    [InlineData(" +cmd", "\"' +cmd\"")]
    [InlineData("@foo", "\"'@foo\"")]
    [InlineData("\tfoo", "\"'\tfoo\"")]
    [InlineData("＝foo", "\"'＝foo\"")]
    public void Csv_escapes_quotes_newlines_and_spreadsheet_formulas(string value, string expected) =>
        Assert.Equal(expected, StorageAnalysisCsv.Escape(value));

    [Fact]
    public void Csv_preserves_report_scope_status_and_all_sections()
    {
        var now = DateTimeOffset.UnixEpoch.AddYears(55);
        var report = Report("photos/", now) with
        {
            Status = AnalysisStatus.LimitReached,
            Folders = [new("photos/照片/", 1234, 1, false)],
            FileTypes = [new(AnalysisFileType.Image, 1234, 1)],
            SizeRanges = [new(AnalysisSizeRange.Under1MiB, 1234, 1)],
            AgeRanges = [new(AnalysisAgeRange.Under7Days, 1234, 1)],
            LargestFiles = [new("=photo.jpg", 1234, now)]
        };
        using var writer = new StringWriter(CultureInfo.GetCultureInfo("de-DE"));
        StorageAnalysisCsv.Write(writer, report);
        var lines = writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(7, lines.Length);
        Assert.All(lines.Skip(1), line => Assert.StartsWith("\"assets\",\"photos/\",\"LimitReached\"", line, StringComparison.Ordinal));
        Assert.Contains("\"photos/照片/\"", writer.ToString());
        Assert.Contains("\"'=photo.jpg\"", writer.ToString());
        Assert.Contains("\"1234\"", writer.ToString());
        foreach (var section in new[] { "summary", "folder", "fileType", "sizeRange", "ageRange", "largestFile" })
            Assert.Contains("\"" + section + "\"", writer.ToString());
    }

    private static StorageConnection Connection() => new(Guid.NewGuid(), "Test", StorageProviderKind.Minio,
        "http://127.0.0.1:9000", "us-east-1", "Cavdeck:test");
    private static StorageAnalysisResult Report(string prefix, DateTimeOffset now) =>
        new("assets", prefix, 1234, 1, 1, [], [], [], 1, now.AddSeconds(-2), now, AnalysisStatus.Completed, false);
}
