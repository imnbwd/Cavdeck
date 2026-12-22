using System.Text.Json;
using Cavdeck.Application.Analysis;
using Xunit;

namespace Cavdeck.Cli.Tests;

public sealed class StorageAnalysisOutputTests
{
    [Fact]
    public void Analyze_reports_additive_ranges_in_json_and_terminal_table()
    {
        var now = DateTimeOffset.UtcNow;
        var result = new StorageAnalysisResult("assets", "photos/", 1024, 1, 0,
            [new("photos/", 1024, 1, true)], [new(AnalysisFileType.Image, 1024, 1)],
            [new("photos/image.jpg", 1024, now)], 1, now, now, AnalysisStatus.Completed, false)
        {
            SizeRanges = [new(AnalysisSizeRange.Under1MiB, 1024, 1)],
            AgeRanges = [new(AnalysisAgeRange.Under7Days, 1024, 1)]
        };
        var document = JsonSerializer.SerializeToElement(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("Completed", document.GetProperty("status").GetString());
        Assert.Equal("Under1MiB", document.GetProperty("sizeRanges")[0].GetProperty("range").GetString());
        Assert.Equal("Under7Days", document.GetProperty("ageRanges")[0].GetProperty("range").GetString());
        Assert.Equal(1024, document.GetProperty("sizeBytes").GetInt64());
        using var writer = new StringWriter();
        CliTableWriter.WriteStorageAnalysis(document, false, writer);
        Assert.Contains("Under1MiB", writer.ToString());
        Assert.Contains("Under7Days", writer.ToString());
        Assert.Contains("photos/image.jpg", writer.ToString());
    }
}
