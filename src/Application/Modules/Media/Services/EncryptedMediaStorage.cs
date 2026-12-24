using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace TrustSign.Application.Modules.Media;

/// <summary>
/// Mã hóa AES-256-GCM mọi tệp ngay trước khi vào kho và giải mã khi đọc, để kho (ổ đĩa, MinIO, S3) không thấy nội dung.
/// Tệp trong kho = Header + bản mã; tệp không có Header là tệp lưu từ trước khi có mã hóa, trả nguyên.
/// </summary>
internal sealed class EncryptedMediaStorage(IMediaStorage store, IOptions<MediaOptions> options) : IMediaStorage, IDisposable
{
    private const string EncryptedMarker = "_system/encrypted";

    private readonly AesMediaCipher _cipher = new(options, "trustsign-files-v1");

    private static ReadOnlySpan<byte> Header => "TSENC1\0\0"u8;

    /// <summary>Chuẩn bị kho S3 và mã hóa một lần các tệp đang có. Dừng giữa chừng thì lần khởi động sau làm tiếp.</summary>
    public async Task InitializeAsync(CancellationToken cancel = default)
    {
        // shortcut: kho ổ đĩa không mã hóa lại tệp cũ (chỉ tệp mới), thêm khi có bản triển khai dùng ổ đĩa.
        if (store is not S3MediaStorage s3)
        {
            return;
        }

        await s3.InitializeAsync(cancel);
        if (await s3.ReadAsync(EncryptedMarker, cancel) is not null)
        {
            return;
        }

        foreach (string key in await s3.ListKeysAsync(cancel))
        {
            if (!key.StartsWith("_system/", StringComparison.Ordinal) &&
                await s3.ReadAsync(key, cancel) is { } bytes &&
                !bytes.AsSpan().StartsWith(Header))
            {
                await SaveAsync(key, bytes, cancel);
            }
        }

        await s3.SaveAsync(EncryptedMarker, "1"u8.ToArray(), cancel);
    }

    public Task SaveAsync(string storageKey, ReadOnlyMemory<byte> bytes, CancellationToken cancel = default) =>
        store.SaveAsync(storageKey, (byte[])[.. Header, .. _cipher.Encrypt(bytes.ToArray())], cancel);

    public async Task<byte[]?> ReadAsync(string storageKey, CancellationToken cancel = default)
    {
        byte[]? stored = await store.ReadAsync(storageKey, cancel);
        return stored is null || !stored.AsSpan().StartsWith(Header) ? stored : _cipher.Decrypt(stored[Header.Length..]);
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancel = default) => store.DeleteAsync(storageKey, cancel);

    public void Dispose() => (store as IDisposable)?.Dispose();
}

/// <summary>Chạy xong trước khi API nhận request, nên không ai đọc kho khi tệp cũ chưa chép và mã hóa đủ.</summary>
internal sealed class MediaStorageStartup(IMediaStorage storage) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) =>
        storage is EncryptedMediaStorage encrypted ? encrypted.InitializeAsync(cancellationToken) : Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
