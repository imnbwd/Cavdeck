using System.Globalization;
using System.Resources;
using Cavdeck.App.Features.StorageAnalysis;
using Cavdeck.App.Localization;
using Cavdeck.Application.Analysis;
using Xunit;

namespace Cavdeck.App.Tests;

public sealed class StorageAnalysisDisplayTextTests
{
    private static readonly ResourceManager Strings = new("Cavdeck.App.Resources.Strings", typeof(LocalizationService).Assembly);

    [Theory]
    [InlineData(AnalysisStatus.Completed, 0, 0, "Empty")]
    [InlineData(AnalysisStatus.Completed, 3, 0, "Analysis_NoMatchingResults")]
    [InlineData(AnalysisStatus.Completed, 3, 1, null)]
    [InlineData(AnalysisStatus.Ready, 0, 0, null)]
    [InlineData(AnalysisStatus.Scanning, 0, 0, null)]
    [InlineData(AnalysisStatus.Cancelled, 0, 0, null)]
    [InlineData(AnalysisStatus.LimitReached, 0, 0, null)]
    [InlineData(AnalysisStatus.Failed, 0, 0, null)]
    public void Empty_messages_never_claim_partial_reports_are_empty(
        AnalysisStatus status, int available, int visible, string? expected) =>
        Assert.Equal(expected, StorageAnalysisDisplayText.EmptyListKey(status, available, visible, "Empty"));

    [Theory]
    [InlineData(0, "0.0%")]
    [InlineData(0.00001, "<0.1%")]
    [InlineData(0.099, "<0.1%")]
    [InlineData(0.1, "0.1%")]
    [InlineData(68.13, "68.1%")]
    public void Share_distinguishes_small_positive_values_from_zero(double percent, string expected)
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        // .NET culture data can place a space before percent; honor the user's convention.
        Assert.Equal(expected, StorageAnalysisDisplayText.FormatShare(percent, culture).Replace(" ", ""));
    }

    [Fact]
    public void Percent_and_duration_respect_locale()
    {
        var culture = CultureInfo.GetCultureInfo("de-DE");
        Assert.StartsWith("<0,1", StorageAnalysisDisplayText.FormatShare(0.003, culture));
        Assert.Equal("0,98 s", StorageAnalysisDisplayText.FormatDuration(TimeSpan.FromSeconds(0.9795744),
            culture, key => Strings.GetString(key, culture)!));
    }

    [Theory]
    [InlineData(0.9795744, "0.98 s")]
    [InlineData(12.34, "12.3 s")]
    [InlineData(59.99, "1 min 0 s")]
    [InlineData(64.0, "1 min 4 s")]
    [InlineData(90061.0, "25 h 1 min")]
    public void Duration_is_compact_and_does_not_wrap_at_a_day(double seconds, string expected)
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal(expected, StorageAnalysisDisplayText.FormatDuration(TimeSpan.FromSeconds(seconds),
            culture, key => Strings.GetString(key, culture)!));
    }

    [Theory]
    [InlineData(0, "0 LIST requests")]
    [InlineData(1, "1 LIST request")]
    [InlineData(1200, "1,200 LIST requests")]
    public void Request_count_uses_singular_plural_and_grouping(long count, string expected)
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal(expected, StorageAnalysisDisplayText.FormatRequests(count, culture,
            key => Strings.GetString(key, culture)!));
    }
}
