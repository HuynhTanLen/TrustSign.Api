using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;

namespace TrustSign.Application.Modules.Media;

/// <summary>Kho S3 (MinIO, Cloudflare R2, Amazon S3...). Dùng khi có Media:S3Endpoint, khóa giữ nguyên như khi lưu trên ổ đĩa.</summary>
internal sealed class S3MediaStorage : IMediaStorage, IDisposable
{
    private const string DiskCopiedMarker = "_system/disk-copied";

    private readonly AmazonS3Client _client;
    private readonly string _bucket;
    private readonly string _diskRoot;

    public S3MediaStorage(IOptions<MediaOptions> options)
    {
        MediaOptions media = options.Value;
        _bucket = media.S3Bucket;
        _diskRoot = LocalMediaStorage.ResolveRoot(media.StorageRootPath);
        _client = new AmazonS3Client(
            new BasicAWSCredentials(media.S3AccessKey, media.S3SecretKey),
            new AmazonS3Config
            {
                ServiceURL = media.S3Endpoint,
                AuthenticationRegion = media.S3Region,
                ForcePathStyle = true, // MinIO nội bộ không có tên miền con cho từng bucket
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            });
    }

    /// <summary>Tạo bucket nếu chưa có, rồi chép tệp trên ổ đĩa sang đúng một lần: chép lại sẽ làm tệp đã xóa sống dậy.</summary>
    public async Task InitializeAsync(CancellationToken cancel = default)
    {
        try
        {
            await _client.PutBucketAsync(_bucket, cancel);
        }
        catch (AmazonS3Exception e) when (e.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
        {
        }

        if (await ReadAsync(DiskCopiedMarker, cancel) is not null)
        {
            return;
        }

        if (Directory.Exists(_diskRoot))
        {
            foreach (string file in Directory.EnumerateFiles(_diskRoot, "*", SearchOption.AllDirectories))
            {
                string key = Path.GetRelativePath(_diskRoot, file).Replace('\\', '/');
                await SaveAsync(key, await File.ReadAllBytesAsync(file, cancel), cancel);
            }
        }

        await SaveAsync(DiskCopiedMarker, "1"u8.ToArray(), cancel);
    }

    public async Task SaveAsync(string storageKey, ReadOnlyMemory<byte> bytes, CancellationToken cancel = default)
    {
        using MemoryStream body = new(bytes.ToArray(), writable: false);
        await _client.PutObjectAsync(new PutObjectRequest { BucketName = _bucket, Key = storageKey, InputStream = body }, cancel);
    }

    public async Task<byte[]?> ReadAsync(string storageKey, CancellationToken cancel = default)
    {
        try
        {
            using GetObjectResponse response = await _client.GetObjectAsync(_bucket, storageKey, cancel);
            using MemoryStream copy = new();
            await response.ResponseStream.CopyToAsync(copy, cancel);
            return copy.ToArray();
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound && e.ErrorCode == "NoSuchKey")
        {
            return null; // sai bucket (NoSuchBucket) là lỗi cấu hình, phải báo ra chứ không coi như thiếu tệp
        }
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancel = default) =>
        _client.DeleteObjectAsync(_bucket, storageKey, cancel);

    /// <summary>Lấy hết khóa trước khi trả về, để người gọi ghi đè tệp mà không làm lệch danh sách.</summary>
    public async Task<List<string>> ListKeysAsync(CancellationToken cancel = default)
    {
        List<string> keys = [];
        ListObjectsV2Request request = new() { BucketName = _bucket };
        ListObjectsV2Response page;
        do
        {
            page = await _client.ListObjectsV2Async(request, cancel);
            keys.AddRange((page.S3Objects ?? []).Select(o => o.Key));
            request.ContinuationToken = page.NextContinuationToken;
        }
        while (page.IsTruncated == true);

        return keys;
    }

    public void Dispose() => _client.Dispose();
}
