using System.IO;
using System.Text;
using Cavdeck.App.Features.StorageAnalysis;
using Xunit;

namespace Cavdeck.App.Tests;

public sealed class StorageAnalysisReportFileTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Successful_export_creates_or_replaces_report_without_leaving_temp_files(bool existing)
    {
        var directory = Directory.CreateTempSubdirectory("cavdeck-analysis-");
        try
        {
            var path = Path.Combine(directory.FullName, "report.json");
            if (existing) File.WriteAllText(path, "old");
            StorageAnalysisReportFile.WriteAtomic(path, stream => stream.Write(Encoding.UTF8.GetBytes("new")));
            Assert.Equal("new", File.ReadAllText(path));
            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory.FullName)));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Failed_export_preserves_old_report_or_leaves_destination_absent(bool existing)
    {
        var directory = Directory.CreateTempSubdirectory("cavdeck-analysis-");
        try
        {
            var path = Path.Combine(directory.FullName, "report.csv");
            if (existing) File.WriteAllText(path, "old");
            Assert.Throws<IOException>(() => StorageAnalysisReportFile.WriteAtomic(path, stream =>
            {
                stream.WriteByte(1);
                throw new IOException("simulated write failure");
            }));
            if (existing)
            {
                Assert.Equal("old", File.ReadAllText(path));
                Assert.Equal(path, Assert.Single(Directory.GetFiles(directory.FullName)));
            }
            else
            {
                Assert.False(File.Exists(path));
                Assert.Empty(Directory.GetFiles(directory.FullName));
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void Suggested_name_is_scope_specific_and_safe()
    {
        var name = StorageAnalysisReportFile.DefaultName("my-bucket", "parent/报告 *?:/",DateTimeOffset.UnixEpoch);
        Assert.StartsWith("storage-analysis-my-bucket-报告-", name);
        Assert.DoesNotContain(name, character => Path.GetInvalidFileNameChars().Contains(character));
        Assert.True(name.Length < 160);
    }
}
