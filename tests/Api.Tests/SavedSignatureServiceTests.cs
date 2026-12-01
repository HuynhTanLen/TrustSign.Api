using TrustSign.Application.Modules.Contracts;
using TrustSign.Application.Modules.Signing;
using TrustSign.Common;
using TrustSign.Common.Errors;
using TrustSign.Domain.Entities.Signing;
using TrustSign.Domain.IRepositories.Signing;

namespace TrustSign.Api.Tests;

/// <summary>F27: chữ ký mẫu của từng tài khoản.</summary>
public sealed class SavedSignatureServiceTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private const string Png =
        "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private sealed class InMemoryRepo : ISavedSignatureRepository
    {
        public List<SavedSignature> Rows { get; } = [];

        public Task<IReadOnlyList<SavedSignature>> ListByUserAsync(Guid userId, CancellationToken cancel) =>
            Task.FromResult<IReadOnlyList<SavedSignature>>(Rows.Where(s => s.UserId == userId).OrderByDescending(s => s.CreatedAt).ToList());

        public Task AddAsync(SavedSignature signature, CancellationToken cancel)
        {
            Rows.Add(signature);
            return Task.CompletedTask;
        }

        public void Remove(SavedSignature signature) => Rows.Remove(signature);

        public Task SaveChangesAsync(CancellationToken cancel) => Task.CompletedTask;
    }

    private sealed class TickingClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 11, 26, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now = _now.AddSeconds(1);
    }

    private readonly InMemoryRepo _repo = new();
    private readonly SavedSignatureService _service;
    private readonly Guid _me = Guid.NewGuid();
    private readonly Guid _other = Guid.NewGuid();

    public SavedSignatureServiceTests() => _service = new SavedSignatureService(_repo, new ContractPdfGenerator(), new TickingClock());

    private async Task<SavedSignatureDto> AddAsync(Guid user, string label, string kind = "Draw") =>
        (await _service.CreateAsync(user, new CreateSavedSignatureRequestDto(label, kind, Png), Cancel)).Value;

    [Fact]
    public async Task First_signature_becomes_default_and_image_round_trips_as_data_url()
    {
        SavedSignatureDto first = await AddAsync(_me, "  Chữ ký chính  ");
        SavedSignatureDto second = await AddAsync(_me, "Ký tắt", "Type");

        Assert.True(first.IsDefault);
        Assert.False(second.IsDefault);
        Assert.Equal("Chữ ký chính", first.Label);
        Assert.Equal("Type", second.Kind);
        Assert.Equal(Png, first.ImageUrl);
        Assert.Equal([second.Id, first.Id], (await _service.ListAsync(_me, Cancel)).Select(s => s.Id));
        Assert.Empty(await _service.ListAsync(_other, Cancel));
    }

    [Theory]
    [InlineData("", Png)]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx", Png)]
    [InlineData("Ổn", "data:image/png;base64,iVBORw0KGgoAAAAA")]
    [InlineData("Ổn", null)]
    public async Task Invalid_label_or_image_is_refused(string label, string? png)
    {
        Result<SavedSignatureDto> result = await _service.CreateAsync(_me, new CreateSavedSignatureRequestDto(label, "Draw", png), Cancel);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Error, new[] { SigningErrors.SavedSignatureLabelInvalid, SigningErrors.SignatureImageInvalid });
        Assert.Empty(_repo.Rows);
    }

    [Fact]
    public async Task At_most_ten_per_user()
    {
        for (int i = 0; i < SavedSignature.MaxPerUser; i++)
        {
            await AddAsync(_me, $"Mẫu {i}");
        }

        Result<SavedSignatureDto> eleventh = await _service.CreateAsync(_me, new CreateSavedSignatureRequestDto("Thừa", "Draw", Png), Cancel);
        Assert.Equal(SigningErrors.SavedSignatureLimitReached, eleventh.Error);
        Assert.True((await _service.CreateAsync(_other, new CreateSavedSignatureRequestDto("Người khác", "Draw", Png), Cancel)).IsSuccess);
    }

    [Fact]
    public async Task Default_moves_and_deleting_the_default_promotes_the_newest_remaining()
    {
        SavedSignatureDto a = await AddAsync(_me, "A");
        SavedSignatureDto b = await AddAsync(_me, "B");
        SavedSignatureDto c = await AddAsync(_me, "C");

        Assert.True((await _service.SetDefaultAsync(_me, b.Id, Cancel)).IsSuccess);
        Assert.Equal([b.Id], (await _service.ListAsync(_me, Cancel)).Where(s => s.IsDefault).Select(s => s.Id));

        Assert.True((await _service.DeleteAsync(_me, b.Id, Cancel)).IsSuccess);
        IReadOnlyList<SavedSignatureDto> left = await _service.ListAsync(_me, Cancel);
        Assert.Equal([c.Id, a.Id], left.Select(s => s.Id));
        Assert.Equal([c.Id], left.Where(s => s.IsDefault).Select(s => s.Id));
    }

    [Fact]
    public async Task Another_users_signature_cannot_be_touched()
    {
        SavedSignatureDto mine = await AddAsync(_me, "Của tôi");

        Assert.Equal(SigningErrors.SavedSignatureNotFound, (await _service.SetDefaultAsync(_other, mine.Id, Cancel)).Error);
        Assert.Equal(SigningErrors.SavedSignatureNotFound, (await _service.DeleteAsync(_other, mine.Id, Cancel)).Error);
        Assert.Single(_repo.Rows);
    }
}
