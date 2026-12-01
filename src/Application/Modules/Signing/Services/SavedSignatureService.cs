using TrustSign.Application.Modules.Contracts;
using TrustSign.Common;
using TrustSign.Common.Errors;
using TrustSign.Domain.Entities.Signing;
using TrustSign.Domain.IRepositories.Signing;

namespace TrustSign.Application.Modules.Signing;

internal sealed class SavedSignatureService(
    ISavedSignatureRepository signatures,
    IContractPdfGenerator pdfGenerator,
    TimeProvider timeProvider) : ISavedSignatureService
{
    public async Task<IReadOnlyList<SavedSignatureDto>> ListAsync(Guid userId, CancellationToken cancel) =>
        (await signatures.ListByUserAsync(userId, cancel)).Select(ToDto).ToList();

    public async Task<Result<SavedSignatureDto>> CreateAsync(Guid userId, CreateSavedSignatureRequestDto request, CancellationToken cancel)
    {
        string label = request.Label?.Trim() ?? string.Empty;
        if (label.Length is 0 or > SavedSignature.MaxLabelLength)
        {
            return SigningErrors.SavedSignatureLabelInvalid;
        }

        if (!Enum.TryParse(request.Kind, ignoreCase: true, out SavedSignatureKind kind) || !Enum.IsDefined(kind))
        {
            kind = SavedSignatureKind.Draw;
        }

        // Cùng kiểm tra với ảnh chữ ký lúc ký: đúng PNG, tối đa 512 KB, giải mã được thành ảnh thật.
        byte[]? png = ContractService.DecodeSignaturePng(request.Png);
        if (png is null || !pdfGenerator.IsDecodableImage(png))
        {
            return SigningErrors.SignatureImageInvalid;
        }

        IReadOnlyList<SavedSignature> existing = await signatures.ListByUserAsync(userId, cancel);
        if (existing.Count >= SavedSignature.MaxPerUser)
        {
            return SigningErrors.SavedSignatureLimitReached;
        }

        SavedSignature created = SavedSignature.Create(userId, label, kind, png, isDefault: existing.Count == 0, timeProvider.GetUtcNow());
        await signatures.AddAsync(created, cancel);
        await signatures.SaveChangesAsync(cancel);
        return ToDto(created);
    }

    public async Task<Result> SetDefaultAsync(Guid userId, Guid signatureId, CancellationToken cancel)
    {
        IReadOnlyList<SavedSignature> mine = await signatures.ListByUserAsync(userId, cancel);
        if (mine.All(s => s.Id != signatureId))
        {
            return SigningErrors.SavedSignatureNotFound;
        }

        foreach (SavedSignature s in mine)
        {
            s.SetDefault(s.Id == signatureId);
        }

        await signatures.SaveChangesAsync(cancel);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(Guid userId, Guid signatureId, CancellationToken cancel)
    {
        IReadOnlyList<SavedSignature> mine = await signatures.ListByUserAsync(userId, cancel);
        SavedSignature? target = mine.FirstOrDefault(s => s.Id == signatureId);
        if (target is null)
        {
            return SigningErrors.SavedSignatureNotFound;
        }

        signatures.Remove(target);
        if (target.IsDefault && mine.FirstOrDefault(s => s.Id != signatureId) is { } next)
        {
            next.SetDefault(true);
        }

        await signatures.SaveChangesAsync(cancel);
        return Result.Success();
    }

    private static SavedSignatureDto ToDto(SavedSignature s) => new(
        s.Id,
        s.Label,
        s.Kind.ToString(),
        "data:image/png;base64," + Convert.ToBase64String(s.Png),
        s.IsDefault,
        s.CreatedAt);
}
