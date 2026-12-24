using Microsoft.Extensions.Options;
using TrustSign.Application.Modules.Media;

namespace TrustSign.Api.Tests;

/// <summary>Chạy với MinIO dev (docker compose up -d minio); không có MinIO thì bỏ qua.</summary>
public sealed class S3MediaStorageTests : IDisposable
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "trustsign-s3-" + Guid.NewGuid().ToString("N"));
    private readonly IOptions<MediaOptions> _options;
    private readonly S3MediaStorage _storage;

    public S3MediaStorageTests()
    {
        _options = Options.Create(new MediaOptions
        {
            StorageRootPath = _dir,
            S3Endpoint = "http://localhost:9000",
            S3AccessKey = "trustsign",
            S3SecretKey = "trustsign_dev",
            S3Bucket = "test-" + Guid.NewGuid().ToString("N"),
        });
        _storage = new S3MediaStorage(_options);
    }

    public void Dispose()
    {
        _storage.Dispose();
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public async Task Saves_reads_and_deletes_and_returns_null_for_a_missing_key()
    {
        await SkipWithoutMinioAsync();
        await _storage.InitializeAsync(Cancel);

        await _storage.SaveAsync("tenants/a/hợp đồng.pdf", new byte[] { 1, 2, 3 }, Cancel);
        Assert.Equal(new byte[] { 1, 2, 3 }, await _storage.ReadAsync("tenants/a/hợp đồng.pdf", Cancel));

        await _storage.DeleteAsync("tenants/a/hợp đồng.pdf", Cancel);
        Assert.Null(await _storage.ReadAsync("tenants/a/hợp đồng.pdf", Cancel));
    }

    [Fact]
    public async Task Files_on_disk_are_copied_once_so_a_deleted_file_does_not_come_back()
    {
        await SkipWithoutMinioAsync();
        Directory.CreateDirectory(Path.Combine(_dir, "users", "u1"));
        await File.WriteAllBytesAsync(Path.Combine(_dir, "users", "u1", "avatar.jpg"), [9], Cancel);

        await _storage.InitializeAsync(Cancel);
        Assert.Equal(new byte[] { 9 }, await _storage.ReadAsync("users/u1/avatar.jpg", Cancel));

        await _storage.DeleteAsync("users/u1/avatar.jpg", Cancel);
        await _storage.InitializeAsync(Cancel);
        Assert.Null(await _storage.ReadAsync("users/u1/avatar.jpg", Cancel));
    }

    [Fact]
    public async Task Startup_encrypts_the_plain_files_already_in_the_store()
    {
        await SkipWithoutMinioAsync();
        byte[] pdf = "%PDF-1.7 hop dong cu"u8.ToArray();
        await _storage.InitializeAsync(Cancel);
        await _storage.SaveAsync("tenants/a/original.pdf", pdf, Cancel);

        EncryptedMediaStorage encrypted = new(_storage, _options);
        await encrypted.InitializeAsync(Cancel);
        byte[]? stored = await _storage.ReadAsync("tenants/a/original.pdf", Cancel);
        await encrypted.InitializeAsync(Cancel);

        Assert.NotEqual(pdf, stored);
        Assert.Equal(stored, await _storage.ReadAsync("tenants/a/original.pdf", Cancel));
        Assert.Equal(pdf, await encrypted.ReadAsync("tenants/a/original.pdf", Cancel));
    }

    private async Task SkipWithoutMinioAsync()
    {
        using HttpClient http = new() { Timeout = TimeSpan.FromSeconds(2) };
        try
        {
            await http.GetAsync("http://localhost:9000/minio/health/live", Cancel);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Assert.Skip("Chưa bật MinIO dev.");
        }
    }
}
