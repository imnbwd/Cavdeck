using System.Globalization;
using System.IO;

namespace Cavdeck.App.Features.StorageAnalysis;

internal static class StorageAnalysisReportFile
{
    internal static string DefaultName(string bucket, string prefix, DateTimeOffset timestamp)
    {
        static string SafePart(string value) =>
            new string(value.Take(60).Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray()).Trim('-');

        var folder = SafePart(prefix.TrimEnd('/').Split('/').Last());
        var scope = SafePart(bucket) + (folder.Length == 0 ? "" : "-" + folder);
        return "storage-analysis-" + scope + "-" + timestamp.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
    }

    // Serialize into a sibling file before replacing the chosen destination.
    // A failed or interrupted write must not truncate an existing report.
    internal static void WriteAtomic(string fileName, Action<Stream> write)
    {
        var target = Path.GetFullPath(fileName);
        var temp = Path.Combine(Path.GetDirectoryName(target)!, $".cavdeck-analysis-{Guid.NewGuid():N}.tmp");
        var owned = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                write(stream);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            if (owned)
            {
                try { File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
