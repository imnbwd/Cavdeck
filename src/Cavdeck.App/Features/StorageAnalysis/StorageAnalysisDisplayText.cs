using System.Globalization;
using Cavdeck.Application.Analysis;

namespace Cavdeck.App.Features.StorageAnalysis;

// Display-only formatting. Scan totals and exported values remain unchanged.
internal static class StorageAnalysisDisplayText
{
    internal static string? EmptyListKey(AnalysisStatus status, int available, int visible, string emptyKey) =>
        status != AnalysisStatus.Completed || visible != 0 ? null :
        available == 0 ? emptyKey : "Analysis_NoMatchingResults";

    public static string FormatShare(double percent, CultureInfo culture) =>
        percent > 0 && percent < 0.1
            ? "<" + 0.001.ToString("P1", culture)
            : (percent / 100).ToString("P1", culture);

    public static string FormatRequests(long count, CultureInfo culture, Func<string, string> text) =>
        string.Format(culture, text(count == 1 ? "Analysis_ListRequest" : "Analysis_ListRequests"), count);

    public static string FormatDuration(TimeSpan duration, CultureInfo culture, Func<string, string> text)
    {
        var seconds = Math.Max(0, duration.TotalSeconds);
        var displaySeconds = Math.Round(seconds, seconds < 1 ? 2 : 1);
        if (displaySeconds < 60)
            return string.Format(culture, text("Analysis_DurationSeconds"), displaySeconds.ToString("0.##", culture));

        var rounded = (long)Math.Round(displaySeconds);
        return rounded < 3600
            ? string.Format(culture, text("Analysis_DurationMinutes"), rounded / 60, rounded % 60)
            : string.Format(culture, text("Analysis_DurationHours"), rounded / 3600, rounded % 3600 / 60);
    }
}
