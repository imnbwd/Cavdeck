using System.Net.Http.Headers;
using System.Text;

namespace Cavdeck.Domain.Storage;

public sealed record ObjectHttpMetadata(string? ContentType, string? CacheControl,
    string? ContentDisposition, string? ContentEncoding, string? ContentLanguage, string? Expires);

public sealed record ObjectMetadataValues(ObjectHttpMetadata Http, IReadOnlyDictionary<string, string> Custom)
{
    public bool SameAs(ObjectMetadataValues other) => Http == other.Http &&
        Custom.Count == other.Custom.Count &&
        Custom.All(pair => other.Custom.TryGetValue(pair.Key, out var value) && value == pair.Value);
}

public enum MetadataEditBlock { None, ReadOnly, Provider, LargeObject, Incomplete, ProtectedObject, UnverifiedPolicy, Encryption, Retention, StorageClass }
public enum MetadataValidation
{
    None, InvalidHeader, InvalidKey, DuplicateKey, TooLarge, InvalidContentType, InvalidExpires,
    InvalidCacheControl, InvalidContentDisposition, InvalidContentEncoding, InvalidContentLanguage
}

public sealed record ObjectMetadataSnapshot(ObjectHead Head, DateTimeOffset? LastModified,
    string? StorageClass, string? Encryption, string? VersionId, string? WebsiteRedirect,
    ObjectMetadataValues Values, MetadataEditBlock EditBlock)
{
    public bool SameRevision(ObjectMetadataSnapshot other) => Head == other.Head &&
        LastModified == other.LastModified && StorageClass == other.StorageClass &&
        Encryption == other.Encryption && VersionId == other.VersionId &&
        WebsiteRedirect == other.WebsiteRedirect && Values.SameAs(other.Values);
}

public static class ObjectMetadataRules
{
    public const long MaxCustomMetadataBytes = 2048;

    public static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    public static bool IsSupportedEncryption(string? value) =>
        NormalizeOptional(value) is null or "AES256" or "None";

    public static MetadataValidation ValidateCustomKey(string? key) =>
        string.IsNullOrEmpty(key) ||
        key.StartsWith("x-amz-meta-", StringComparison.OrdinalIgnoreCase) ||
        !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
            ? MetadataValidation.InvalidKey
            : MetadataValidation.None;

    public static MetadataValidation ValidateCustomValue(string? value) =>
        ValidHeader(value) ? MetadataValidation.None : MetadataValidation.InvalidHeader;

    public static long CustomMetadataSizeBytes(IEnumerable<KeyValuePair<string, string>> custom)
    {
        ArgumentNullException.ThrowIfNull(custom);
        long bytes = 0;
        foreach (var pair in custom)
            bytes = checked(bytes + Encoding.UTF8.GetByteCount(pair.Key) + Encoding.UTF8.GetByteCount(pair.Value));
        return bytes;
    }

    public static MetadataValidation Validate(ObjectMetadataValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(values.Http);
        ArgumentNullException.ThrowIfNull(values.Custom);

        var h = values.Http;
        if (new[] { h.ContentType, h.CacheControl, h.ContentDisposition, h.ContentEncoding,
            h.ContentLanguage, h.Expires }.Any(value => !ValidHeader(value)))
            return MetadataValidation.InvalidHeader;
        if (h.ContentType is not null && !MediaTypeHeaderValue.TryParse(h.ContentType, out _))
            return MetadataValidation.InvalidContentType;
        if (h.CacheControl is not null && !CacheControlHeaderValue.TryParse(h.CacheControl, out _))
            return MetadataValidation.InvalidCacheControl;
        if (h.ContentDisposition is not null && !ContentDispositionHeaderValue.TryParse(h.ContentDisposition, out _))
            return MetadataValidation.InvalidContentDisposition;
        if (h.ContentEncoding is not null && !ValidTokenList(h.ContentEncoding))
            return MetadataValidation.InvalidContentEncoding;
        if (h.ContentLanguage is not null && !ValidLanguageList(h.ContentLanguage))
            return MetadataValidation.InvalidContentLanguage;
        if (h.Expires is not null && !DateTimeOffset.TryParseExact(h.Expires, "r",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out _))
            return MetadataValidation.InvalidExpires;

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in values.Custom)
        {
            var keyIssue = ValidateCustomKey(pair.Key);
            if (keyIssue != MetadataValidation.None) return keyIssue;
            if (!keys.Add(pair.Key)) return MetadataValidation.DuplicateKey;
            var valueIssue = ValidateCustomValue(pair.Value);
            if (valueIssue != MetadataValidation.None) return valueIssue;
        }
        return CustomMetadataSizeBytes(values.Custom) > MaxCustomMetadataBytes
            ? MetadataValidation.TooLarge
            : MetadataValidation.None;
    }

    // Restrict values to printable ASCII to avoid SDK/provider-specific header encoding.
    private static bool ValidHeader(string? value) => value is null || value.All(c => c >= 32 && c <= 126);

    private static bool ValidTokenList(string value) =>
        value.Split(',').All(item => IsToken(item.Trim()));

    private static bool IsToken(string value) => value.Length > 0 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c));

    private static bool ValidLanguageList(string value) => value.Split(',').All(item =>
    {
        var subtags = item.Trim().Split('-');
        return subtags.Length > 0 &&
            subtags[0].Length is >= 1 and <= 8 && subtags[0].All(char.IsAsciiLetter) &&
            subtags.Skip(1).All(part => part.Length is >= 1 and <= 8 && part.All(char.IsAsciiLetterOrDigit));
    });

    public static MetadataEditBlock BasicBlock(StorageConnection connection, ObjectMetadataSnapshot snapshot)
    {
        if (connection.IsReadOnly) return MetadataEditBlock.ReadOnly;
        var capabilities = ConnectionPlanner.Capabilities(connection.Provider);
        if (!capabilities.CanEditObjectMetadata || capabilities.MaxSingleCopySizeBytes is not { } limit || limit <= 0)
            return MetadataEditBlock.Provider;
        if (snapshot.Head.SizeBytes < 0 || string.IsNullOrEmpty(snapshot.Head.ETag) || snapshot.LastModified is null)
            return MetadataEditBlock.Incomplete;
        if (snapshot.Head.SizeBytes > limit) return MetadataEditBlock.LargeObject;
        return snapshot.EditBlock;
    }
}
