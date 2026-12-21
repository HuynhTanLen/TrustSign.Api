using Microsoft.EntityFrameworkCore;
using TrustSign.Common.Enums;
using TrustSign.Domain.Entities.Contracts;
using TrustSign.Domain.IRepositories.Contracts;

namespace TrustSign.Domain.Repositories.Contracts;

internal sealed class EfContractTemplateRepository(TrustSignDbContext db) : IContractTemplateRepository
{
    public async Task<IReadOnlyList<ContractTemplate>> ListByTenantAsync(Guid tenantId, CancellationToken cancel) =>
        await db.ContractTemplates
            .Where(t => t.TenantId == tenantId)
            .OrderByDescending(t => t.UpdatedAt)
            .ToListAsync(cancel);

    public Task<ContractTemplate?> FindByIdAsync(Guid tenantId, Guid templateId, CancellationToken cancel) =>
        db.ContractTemplates.FirstOrDefaultAsync(t => t.Id == templateId && t.TenantId == tenantId, cancel);

    public async Task AddAsync(ContractTemplate template, CancellationToken cancel)
    {
        db.ContractTemplates.Add(template);
        await db.SaveChangesAsync(cancel);
    }

    public void Remove(ContractTemplate template) => db.ContractTemplates.Remove(template);

    public Task SaveChangesAsync(CancellationToken cancel) => db.SaveChangesAsync(cancel);
}

internal sealed class EfContractRepository(TrustSignDbContext db) : IContractRepository
{
    public async Task<IReadOnlyList<Contract>> ListByTenantAsync(
        Guid tenantId,
        string? query,
        ContractStatus? status,
        CancellationToken cancel)
    {
        IQueryable<Contract> q = db.Contracts
            .Include(c => c.Signers)
            .Where(c => c.TenantId == tenantId);

        if (status.HasValue)
        {
            q = q.Where(c => c.Status == status.Value);
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            string pattern = $"%{query.Trim()}%";
            q = q.Where(c =>
                EF.Functions.ILike(c.Title, pattern) ||
                EF.Functions.ILike(c.Code, pattern) ||
                c.Signers.Any(s => EF.Functions.ILike(s.FullName, pattern) || EF.Functions.ILike(s.Email, pattern)));
        }

        return await q
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(cancel);
    }

    public Task<Contract?> FindByIdAsync(Guid tenantId, Guid contractId, CancellationToken cancel) =>
        db.Contracts
            .Include(c => c.Signers)
            .FirstOrDefaultAsync(c => c.Id == contractId && c.TenantId == tenantId, cancel);

    public Task<Contract?> FindByCodeAsync(Guid tenantId, string code, CancellationToken cancel) =>
        db.Contracts
            .Include(c => c.Signers)
            .FirstOrDefaultAsync(c => c.Code == code && c.TenantId == tenantId, cancel);

    // shortcut: cột current_file_hash chưa có chỉ mục nên đây là quét cả bảng, đủ cho quy mô khóa luận; thêm chỉ mục khi bảng hợp đồng lớn.
    public Task<Contract?> FindBySignedFileHashAsync(string sha256Hex, CancellationToken cancel) =>
        db.Contracts
            .Include(c => c.Signers)
            .FirstOrDefaultAsync(c => c.CurrentFileHash == sha256Hex && c.CurrentFileHash != c.OriginalFileHash, cancel);

    public Task<Contract?> FindByIdAsync(Guid contractId, CancellationToken cancel) =>
        db.Contracts
            .Include(c => c.Signers)
            .FirstOrDefaultAsync(c => c.Id == contractId, cancel);

    public Task<bool> CodeExistsAsync(string code, CancellationToken cancel) =>
        db.Contracts.AnyAsync(c => c.Code == code, cancel);

    public async Task AddAsync(Contract contract, CancellationToken cancel)
    {
        db.Contracts.Add(contract);
        await db.SaveChangesAsync(cancel);
    }

    public async Task ReplaceSignersAsync(
        Contract contract,
        IReadOnlyList<ContractSigner> newSigners,
        CancellationToken cancel)
    {
        await db.ContractSigners
            .Where(s => s.ContractId == contract.Id)
            .ExecuteDeleteAsync(cancel);

        db.ContractSigners.AddRange(newSigners);
        await db.SaveChangesAsync(cancel);
    }

    public async Task<IReadOnlyList<Contract>> ExpireDueAsync(DateTimeOffset now, CancellationToken cancel)
    {
        List<Contract> due = await db.Contracts
            .Where(c => (c.Status == ContractStatus.Pending || c.Status == ContractStatus.Signing) &&
                        c.DueAt != null && c.DueAt <= now)
            .ToListAsync(cancel);
        foreach (Contract contract in due)
        {
            contract.MarkExpiredIfDue(now);
        }

        // Lưu qua change tracker để concurrency token chặn hợp đồng vừa bị hủy giữa chừng; lỗi thì lượt quét sau thử lại.
        await db.SaveChangesAsync(cancel);
        return due;
    }

    public async Task<IReadOnlyList<Contract>> ListDueReminderCandidatesAsync(DateTimeOffset now, DateTimeOffset until, CancellationToken cancel) =>
        await db.Contracts
            .Include(c => c.Signers)
            .Where(c => (c.Status == ContractStatus.Pending || c.Status == ContractStatus.Signing) &&
                        c.DueReminderSentAt == null && c.DueAt > now && c.DueAt <= until)
            .ToListAsync(cancel);

    public Task SaveChangesAsync(CancellationToken cancel) => db.SaveChangesAsync(cancel);
}
