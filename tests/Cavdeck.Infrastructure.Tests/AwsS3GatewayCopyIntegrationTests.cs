using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Cavdeck.Infrastructure.S3;
using Cavdeck.Domain.Storage;
using Xunit;

namespace Cavdeck.Infrastructure.Tests;

public sealed class AwsS3GatewayCopyIntegrationTests
{
    [Fact]
    public async Task Metadata_update_preserves_object_bytes_and_replaces_metadata_on_minio()
    {
        var endpoint = Environment.GetEnvironmentVariable("CAVDECK_TEST_MINIO_ENDPOINT");
        if (string.IsNullOrEmpty(endpoint))
            return;

        var access = Environment.GetEnvironmentVariable("CAVDECK_TEST_MINIO_ACCESS_KEY") ?? "testadmin";
        var secret = Environment.GetEnvironmentVariable("CAVDECK_TEST_MINIO_SECRET_KEY") ?? "testsecret123";
        var config = new AmazonS3Config
        {
            ServiceURL = endpoint,
            AuthenticationRegion = "us-east-1",
            ForcePathStyle = true,
            UseHttp = endpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase),
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
        };
        using var client = new AmazonS3Client(new BasicAWSCredentials(access, secret), config);
        var bucket = "cavdeck-metadata-" + Guid.NewGuid().ToString("N");
        await client.PutBucketAsync(new PutBucketRequest { BucketName = bucket });
        try
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes("metadata update must not change object bytes");
            using var input = new MemoryStream(bytes);
            var put = new PutObjectRequest
            {
                BucketName = bucket,
                Key = "metadata.txt",
                InputStream = input,
                ContentType = "text/plain",
                AutoCloseStream = false
            };
            put.Metadata.Add("legacy", "remove-me");
            await client.PutObjectAsync(put);

            var session = new S3Session
            {
                AccessKeyId = access,
                SecretAccessKey = secret,
                Region = "us-east-1",
                ServiceUrl = endpoint,
                ForcePathStyle = true
            };
            var connection = new StorageConnection(Guid.NewGuid(), "MinIO", StorageProviderKind.Minio,
                endpoint, "us-east-1", "test");
            using var gateway = new AwsS3Gateway();
            var original = await gateway.ReadMetadataAsync(session, connection, bucket, "metadata.txt", default);
            var desired = new ObjectMetadataValues(
                original.Values.Http with { ContentType = "application/x-cavdeck-test", CacheControl = "no-cache" },
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["project"] = "metadata-test" });

            var updated = await gateway.UpdateMetadataAsync(session, connection, original, desired, default);

            Assert.Equal(desired.Http, updated.Values.Http);
            Assert.Equal("metadata-test", updated.Values.Custom["project"]);
            Assert.DoesNotContain("legacy", updated.Values.Custom.Keys);
            using var output = await client.GetObjectAsync(bucket, "metadata.txt");
            using var buffer = new MemoryStream();
            await output.ResponseStream.CopyToAsync(buffer);
            Assert.Equal(bytes, buffer.ToArray());
            Assert.Equal("application/x-cavdeck-test", output.Headers.ContentType);
            Assert.Equal("metadata-test", output.Metadata["project"]);
        }
        finally
        {
            await client.DeleteObjectAsync(bucket, "metadata.txt");
            await client.DeleteBucketAsync(bucket);
        }
    }

    [Fact]
    public async Task Multipart_copy_preserves_content_type_metadata_and_bytes_on_minio()
    {
        var endpoint = Environment.GetEnvironmentVariable("CAVDECK_TEST_MINIO_ENDPOINT");
        if (string.IsNullOrEmpty(endpoint))
            return;

        var access = Environment.GetEnvironmentVariable("CAVDECK_TEST_MINIO_ACCESS_KEY") ?? "testadmin";
        var secret = Environment.GetEnvironmentVariable("CAVDECK_TEST_MINIO_SECRET_KEY") ?? "testsecret123";
        var config = new AmazonS3Config
        {
            ServiceURL = endpoint,
            AuthenticationRegion = "us-east-1",
            ForcePathStyle = true,
            UseHttp = endpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase),
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
        };
        using var client = new AmazonS3Client(new BasicAWSCredentials(access, secret), config);
        var bucket = "cavdeck-copy-" + Guid.NewGuid().ToString("N");
        await client.PutBucketAsync(new PutBucketRequest { BucketName = bucket });
        try
        {
            var bytes = new byte[6 * 1024 * 1024 + 7];
            for (var index = 0; index < bytes.Length; index++)
                bytes[index] = (byte)(index % 251);
            using var input = new MemoryStream(bytes);
            var put = new PutObjectRequest
            {
                BucketName = bucket,
                Key = "source.bin",
                InputStream = input,
                ContentType = "application/x-cavdeck-test",
                AutoCloseStream = false
            };
            put.Metadata.Add("sample", "copied");
            await client.PutObjectAsync(put);

            var session = new S3Session
            {
                AccessKeyId = access,
                SecretAccessKey = secret,
                Region = "us-east-1",
                ServiceUrl = endpoint,
                ForcePathStyle = true
            };
            var gateway = new AwsS3Gateway(singleCopyLimit: 5 * 1024 * 1024);
            await gateway.CopyObjectAsync(session, bucket, "source.bin", bucket, "target.bin", CancellationToken.None);

            using var output = await client.GetObjectAsync(bucket, "target.bin");
            using var buffer = new MemoryStream();
            await output.ResponseStream.CopyToAsync(buffer);
            Assert.Equal(bytes, buffer.ToArray());
            Assert.Equal("application/x-cavdeck-test", output.Headers.ContentType);
            Assert.Equal("copied", output.Metadata["sample"]);
        }
        finally
        {
            await client.DeleteObjectAsync(bucket, "target.bin");
            await client.DeleteObjectAsync(bucket, "source.bin");
            await client.DeleteBucketAsync(bucket);
        }
    }
}
