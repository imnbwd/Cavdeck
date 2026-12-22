using System.Globalization;

namespace Cavdeck.Application.Analysis;

/// <summary>Flat UTF-8 report with invariant fields, including scope and partial/completed status on every row.</summary>
public static class StorageAnalysisCsv
{
    public static void Write(TextWriter writer, StorageAnalysisResult report)
    {
        writer.WriteLine("bucket,prefix,status,startedUtc,finishedUtc,listRequests,section,name,sizeBytes,files,lastModifiedUtc,isRootObjects,topLevelFolders");
        void Row(string section, string name, long bytes, long? files, DateTimeOffset? modified = null,
            bool? root = null, int? folders = null)
        {
            string[] cells = [report.Bucket, report.Prefix, report.Status.ToString(), Utc(report.StartedAt),
                Utc(report.FinishedAt), Number(report.ListRequests), section, name, Number(bytes),
                files is { } count ? Number(count) : "", modified is { } date ? Utc(date) : "",
                root is { } isRoot ? (isRoot ? "true" : "false") : "", folders is { } n ? Number(n) : ""];
            writer.WriteLine(string.Join(",", cells.Select(Escape)));
        }

        Row("summary", "", report.SizeBytes, report.Files, folders: report.TopLevelFolders);
        foreach (var folder in report.Folders)
            Row("folder", folder.Prefix, folder.SizeBytes, folder.Files, root: folder.IsRootObjects);
        foreach (var type in report.FileTypes)
            Row("fileType", type.Type.ToString(), type.SizeBytes, type.Files);
        foreach (var range in report.SizeRanges)
            Row("sizeRange", range.Range.ToString(), range.SizeBytes, range.Files);
        foreach (var range in report.AgeRanges)
            Row("ageRange", range.Range.ToString(), range.SizeBytes, range.Files);
        foreach (var file in report.LargestFiles)
            Row("largestFile", file.Key, file.SizeBytes, 1, file.LastModified);
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Utc(DateTimeOffset value) => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    // CSV is intended for spreadsheets. Quote all cells, and neutralize formula-like
    // object keys (including after whitespace). JSON remains the lossless key export.
    internal static string Escape(string value)
    {
        var trimmed = value.TrimStart();
        if ((value.Length > 0 && value[0] is '\t' or '\r' or '\n') ||
            (trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠'))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
