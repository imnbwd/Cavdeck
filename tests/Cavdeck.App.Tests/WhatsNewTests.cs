using Cavdeck.App.Features.Settings;
using Cavdeck.App.Features.Updates;
using Xunit;

namespace Cavdeck.App.Tests;

public sealed class WhatsNewTests
{
    [Theory]
    [InlineData("1.7.0", "1.7.0")]
    [InlineData("1.7.0.0+commit", "1.7.0")]
    [InlineData("1.10.0+commit", "1.10.0")]
    [InlineData("1.7.0-beta", null)]
    [InlineData("1.7", null)]
    [InlineData("1.7.0.2", null)]
    [InlineData("invalid", null)]
    [InlineData(null, null)]
    public void Release_version_is_normalized_to_the_published_tag(string? raw, string? expected) =>
        Assert.Equal(expected, WhatsNewService.ParseReleaseVersion(raw)?.ToString(3));

    [Theory]
    [InlineData("1.7.0", null, false, "Initialize")] // fresh or unverified installation
    [InlineData("1.7.0", null, true, "Notify")] // first introduction via installed update
    [InlineData("1.7.0", "1.6.0", false, "Notify")]
    [InlineData("1.7.0", "1.7.0", true, "None")]
    [InlineData("1.7.0", "1.7.0.0+commit", false, "None")]
    [InlineData("1.7.0", "1.7.1", true, "None")]
    [InlineData("1.10.0", "1.9.0", false, "Notify")]
    [InlineData("1.8.0", "1.6.0", false, "Notify")]
    [InlineData("1.7.0", "invalid", false, "Initialize")]
    [InlineData("1.7.0-beta", "1.6.0", true, "None")]
    public void Only_new_installed_releases_are_notified(string current, string? handled, bool completed,
        string expected) =>
        Assert.Equal(expected, WhatsNewService.Decide(WhatsNewService.ParseReleaseVersion(current),
            handled, completed).ToString());

    [Theory]
    [InlineData("en-US", "1.6.0", "https://cavdeck.com/en/changelog/1.6.0")]
    [InlineData("zh-CN", "1.6.0.0+commit", "https://cavdeck.com/zh-CN/changelog/1.6.0")]
    [InlineData("ja-JP", "1.6.0", "https://cavdeck.com/ja/changelog/1.6.0")]
    [InlineData("de-DE", "1.6.0", "https://cavdeck.com/de/changelog/1.6.0")]
    [InlineData("unsupported", "1.6.0", "https://cavdeck.com/en/changelog/1.6.0")]
    [InlineData("zh-CN", "1.6.0-beta", "https://cavdeck.com/zh-CN/changelog")]
    [InlineData("en-US", "https://untrusted.example", "https://cavdeck.com/en/changelog")]
    public void Changelog_uses_the_fixed_website_locale_and_release_path(string language, string raw,
        string expected)
    {
        var uri = AboutResourceLinks.GetChangelogUri(WhatsNewService.ParseReleaseVersion(raw), language);
        Assert.Equal(expected, uri.AbsoluteUri);
        Assert.Equal(Uri.UriSchemeHttps, uri.Scheme);
        Assert.Equal("cavdeck.com", uri.Host);
    }
}
