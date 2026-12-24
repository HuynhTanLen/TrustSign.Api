using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using TrustSign.Application.Modules.Media;

namespace TrustSign.Api.Tests;

public sealed class EncryptedMediaStorageTests
{
    private const string Key = "tenants/a/contracts/b/original.pdf";
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7 gia tri 100 trieu");
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly MemoryStorage _store = new();
    private readonly EncryptedMediaStorage _storage;

    public EncryptedMediaStorageTests() =>
        _storage = new EncryptedMediaStorage(_store, Options.Create(new MediaOptions { TokenSecret = "test_secret_for_encrypted_storage_2026" }));

    [Fact]
    public async Task The_store_never_sees_the_pdf_but_readers_get_it_back()
    {
        await _storage.SaveAsync(Key, Pdf, Cancel);

        Assert.DoesNotContain("100 trieu", Encoding.Latin1.GetString(_store.Files[Key]), StringComparison.Ordinal);
        Assert.Equal(Pdf, await _storage.ReadAsync(Key, Cancel));
    }

    [Fact]
    public async Task Files_saved_before_encryption_are_still_readable()
    {
        _store.Files[Key] = Pdf;

        Assert.Equal(Pdf, await _storage.ReadAsync(Key, Cancel));
        Assert.Null(await _storage.ReadAsync("khong/co.pdf", Cancel));
    }

    [Fact]
    public async Task A_file_changed_in_the_store_is_rejected()
    {
        await _storage.SaveAsync(Key, Pdf, Cancel);
        _store.Files[Key][^1] ^= 1;

        await Assert.ThrowsAnyAsync<CryptographicException>(() => _storage.ReadAsync(Key, Cancel));
    }

    private sealed class MemoryStorage : IMediaStorage
    {
        public Dictionary<string, byte[]> Files { get; } = [];

        public Task SaveAsync(string storageKey, ReadOnlyMemory<byte> bytes, CancellationToken cancel = default)
        {
            Files[storageKey] = bytes.ToArray();
            return Task.CompletedTask;
        }

        public Task<byte[]?> ReadAsync(string storageKey, CancellationToken cancel = default) =>
            Task.FromResult(Files.GetValueOrDefault(storageKey));

        public Task DeleteAsync(string storageKey, CancellationToken cancel = default)
        {
            Files.Remove(storageKey);
            return Task.CompletedTask;
        }
    }
}
