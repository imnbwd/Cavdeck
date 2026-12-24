namespace Cavdeck.App.Features.Settings;

// Fixed official project routes; never open user-supplied URLs here.
internal enum AboutResource { ProjectPage, Documentation, ReportIssue, License }

internal static class AboutResourceLinks
{
    private const string Repository = "https://github.com/imnbwd/Cavdeck";

    internal static Uri GetUri(AboutResource resource) => resource switch
    {
        AboutResource.ProjectPage => new Uri(Repository),
        AboutResource.Documentation => new Uri(Repository + "/blob/main/README.md"),
        AboutResource.ReportIssue => new Uri(Repository + "/issues/new"),
        AboutResource.License => new Uri(Repository + "/blob/main/LICENSE"),
        _ => throw new ArgumentOutOfRangeException(nameof(resource))
    };

    internal static Uri GetChangelogUri(Version? releaseVersion, string language)
    {
        var locale = language switch
        {
            "zh-CN" => "zh-CN",
            "ja-JP" => "ja",
            "de-DE" => "de",
            _ => "en"
        };
        var path = $"https://cavdeck.com/{locale}/changelog";
        return new Uri(releaseVersion is null ? path : $"{path}/{releaseVersion.ToString(3)}");
    }
}
