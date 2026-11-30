using Cavdeck.Domain.Storage;
using Xunit;

namespace Cavdeck.Domain.Tests;

public sealed class ObjectMetadataTests
{
    private static ObjectMetadataValues Values(string? contentType = "text/plain", string? expires = null,
        IReadOnlyDictionary<string, string>? custom = null) =>
        new(new(contentType, null, null, null, null, expires), custom ?? new Dictionary<string, string>());

    [Fact]
    public void Validation_rejects_duplicate_keys_and_control_characters()
    {
        Assert.Equal(MetadataValidation.DuplicateKey, ObjectMetadataRules.Validate(Values(custom:
            new Dictionary<string, string> { ["Project"] = "a", ["project"] = "b" })));
        Assert.Equal(MetadataValidation.InvalidHeader, ObjectMetadataRules.Validate(Values("text/plain\r\nInjected: yes")));
        Assert.Equal(MetadataValidation.InvalidKey, ObjectMetadataRules.Validate(Values(custom:
            new Dictionary<string, string> { ["x-amz-meta-test"] = "a" })));
        Assert.Equal(MetadataValidation.TooLarge, ObjectMetadataRules.Validate(Values(custom:
            new Dictionary<string, string> { ["k"] = new string('a', 2048) })));
        Assert.Equal(MetadataValidation.InvalidExpires, ObjectMetadataRules.Validate(Values(expires: "tomorrow")));
        Assert.Equal(MetadataValidation.None, ObjectMetadataRules.Validate(Values(expires: "Wed, 21 Oct 2026 07:28:00 GMT")));
    }

    [Fact]
    public void Metadata_only_changes_are_not_identical_revisions()
    {
        var original = new ObjectMetadataSnapshot(new("assets", "a.txt", 4, "etag", "text/plain"),
            DateTimeOffset.UtcNow, "STANDARD", "AES256", null, null, Values(), MetadataEditBlock.None);
        Assert.False(original.SameRevision(original with { Values = Values(custom:
            new Dictionary<string, string> { ["project"] = "other" }) }));
        Assert.True(original.SameRevision(original with { Values = Values() }));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData(" ", true)]
    [InlineData("None", true)]
    [InlineData("AES256", true)]
    [InlineData("aws:kms", false)]
    [InlineData("unknown", false)]
    public void Optional_encryption_header_does_not_block_normal_objects(string? value, bool supported)
    {
        Assert.Equal(supported, ObjectMetadataRules.IsSupportedEncryption(value));
        if (string.IsNullOrWhiteSpace(value))
            Assert.Null(ObjectMetadataRules.NormalizeOptional(value));
    }

    [Fact]
    public void Http_metadata_uses_standard_parsers_and_rejects_malformed_values()
    {
        var valid = new ObjectMetadataValues(
            new("text/plain; charset=utf-8", "public, max-age=3600",
                "attachment; filename=report.pdf", "gzip, br", "en-US, zh-CN", null),
            new Dictionary<string, string>());
        Assert.Equal(MetadataValidation.None, ObjectMetadataRules.Validate(valid));

        Assert.Equal(MetadataValidation.InvalidCacheControl, ObjectMetadataRules.Validate(
            valid with { Http = valid.Http with { CacheControl = "max-age=not-a-number" } }));
        Assert.Equal(MetadataValidation.InvalidContentDisposition, ObjectMetadataRules.Validate(
            valid with { Http = valid.Http with { ContentDisposition = "attachment; filename=\\\"unterminated" } }));
        Assert.Equal(MetadataValidation.InvalidContentEncoding, ObjectMetadataRules.Validate(
            valid with { Http = valid.Http with { ContentEncoding = "gzip,,br" } }));
        Assert.Equal(MetadataValidation.InvalidContentLanguage, ObjectMetadataRules.Validate(
            valid with { Http = valid.Http with { ContentLanguage = "en--US" } }));
    }

    [Fact]
    public void Empty_custom_values_are_valid_and_count_toward_the_metadata_limit()
    {
        var values = Values(custom: new Dictionary<string, string> { ["empty"] = "", ["spaces"] = "  " });
        Assert.Equal(MetadataValidation.None, ObjectMetadataRules.Validate(values));
        Assert.Equal(13, ObjectMetadataRules.CustomMetadataSizeBytes(values.Custom));
    }

    [Fact]
    public void Provider_capabilities_define_the_safe_single_copy_boundary()
    {
        Assert.Equal(5_000_000_000L,
            ConnectionPlanner.Capabilities(StorageProviderKind.AwsS3).MaxSingleCopySizeBytes);
        Assert.Equal(5_000_000_000L,
            ConnectionPlanner.Capabilities(StorageProviderKind.CloudflareR2).MaxSingleCopySizeBytes);
        Assert.Equal(5L * 1024 * 1024 * 1024,
            ConnectionPlanner.Capabilities(StorageProviderKind.Minio).MaxSingleCopySizeBytes);
        Assert.Null(ConnectionPlanner.Capabilities(StorageProviderKind.S3Compatible).MaxSingleCopySizeBytes);

        var connection = new StorageConnection(Guid.NewGuid(), "AWS", StorageProviderKind.AwsS3,
            "", "us-east-1", "test");
        var snapshot = new ObjectMetadataSnapshot(new("assets", "large.bin", 5_000_000_001L, "etag", null),
            DateTimeOffset.UtcNow, "STANDARD", "AES256", null, null, Values(), MetadataEditBlock.None);
        Assert.Equal(MetadataEditBlock.LargeObject, ObjectMetadataRules.BasicBlock(connection, snapshot));
        Assert.Equal(MetadataEditBlock.None, ObjectMetadataRules.BasicBlock(connection,
            snapshot with { Head = snapshot.Head with { SizeBytes = 5_000_000_000L } }));
    }

    [Fact]
    public void R2_is_edit_capable_but_unknown_compatible_providers_are_read_only()
    {
        Assert.True(ConnectionPlanner.Capabilities(StorageProviderKind.CloudflareR2).CanEditObjectMetadata);
        Assert.False(ConnectionPlanner.Capabilities(StorageProviderKind.S3Compatible).CanEditObjectMetadata);
    }
}
