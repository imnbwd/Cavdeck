using System.Text.Json.Serialization;

namespace Cavdeck.Application.Analysis;

[JsonConverter(typeof(JsonStringEnumConverter<AnalysisSizeRange>))]
public enum AnalysisSizeRange { Under1KiB, Under1MiB, Under10MiB, Under100MiB, Under1GiB, AtLeast1GiB }
[JsonConverter(typeof(JsonStringEnumConverter<AnalysisAgeRange>))]
public enum AnalysisAgeRange { Under7Days, Under30Days, Under90Days, Under365Days, AtLeast365Days, Unknown }
public sealed record SizeRangeUsage(AnalysisSizeRange Range, long SizeBytes, long Files);
public sealed record AgeRangeUsage(AnalysisAgeRange Range, long SizeBytes, long Files);

internal sealed class StorageAnalysisBreakdown
{
    private readonly (long Bytes, long Files)[] _sizes = new (long, long)[Enum.GetValues<AnalysisSizeRange>().Length];
    private readonly (long Bytes, long Files)[] _ages = new (long, long)[Enum.GetValues<AnalysisAgeRange>().Length];

    internal static AnalysisSizeRange SizeRange(long bytes) => bytes switch
    {
        < 1024 => AnalysisSizeRange.Under1KiB,
        < 1024L * 1024 => AnalysisSizeRange.Under1MiB,
        < 10L * 1024 * 1024 => AnalysisSizeRange.Under10MiB,
        < 100L * 1024 * 1024 => AnalysisSizeRange.Under100MiB,
        < 1024L * 1024 * 1024 => AnalysisSizeRange.Under1GiB,
        _ => AnalysisSizeRange.AtLeast1GiB
    };

    internal static AnalysisAgeRange AgeRange(DateTimeOffset modified, DateTimeOffset reference)
    {
        if (modified == default || modified > reference) return AnalysisAgeRange.Unknown;
        return (reference - modified).TotalDays switch
        {
            < 7 => AnalysisAgeRange.Under7Days,
            < 30 => AnalysisAgeRange.Under30Days,
            < 90 => AnalysisAgeRange.Under90Days,
            < 365 => AnalysisAgeRange.Under365Days,
            _ => AnalysisAgeRange.AtLeast365Days
        };
    }

    internal void Add(long bytes, DateTimeOffset modified, DateTimeOffset reference)
    {
        var size = (int)SizeRange(bytes);
        var age = (int)AgeRange(modified, reference);
        _sizes[size] = (_sizes[size].Bytes + bytes, _sizes[size].Files + 1);
        _ages[age] = (_ages[age].Bytes + bytes, _ages[age].Files + 1);
    }

    internal SizeRangeUsage[] Sizes() => Enum.GetValues<AnalysisSizeRange>()
        .Select(r => new SizeRangeUsage(r, _sizes[(int)r].Bytes, _sizes[(int)r].Files)).ToArray();

    internal AgeRangeUsage[] Ages() => Enum.GetValues<AnalysisAgeRange>()
        .Select(r => new AgeRangeUsage(r, _ages[(int)r].Bytes, _ages[(int)r].Files)).ToArray();
}
