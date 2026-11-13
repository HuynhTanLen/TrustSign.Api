using Microsoft.Extensions.Options;
using TrustSign.Common.Enums;
using TrustSign.Domain.IRepositories.Identity;

namespace TrustSign.Application.Modules.Identity;

internal sealed class IdentityVerifiedChecker(
    IIdentityVerificationRepository verifications,
    IUserRepository users,
    IOptions<EkycOptions> options) : IIdentityVerifiedChecker
{
    public async Task<bool> IsVerifiedAsync(Guid userId, CancellationToken cancel) =>
        await GetVerifiedFullNameAsync(userId, cancel) is not null;

    public async Task<string?> GetVerifiedFullNameAsync(Guid userId, CancellationToken cancel)
    {
        Domain.Entities.Identity.IdentityVerification? latest = await verifications.FindLatestByUserAsync(userId, cancel);
        if (latest?.Status == IdentityVerificationStatus.Verified)
        {
            return latest.FullName;
        }

        // shortcut: Ekyc:Required=false chỉ để thử luồng khi phát triển, lấy tên tài khoản thay cho tên trên CCCD; bật lại trước khi triển khai thật.
        return options.Value.Required ? null : (await users.FindByIdAsync(userId, cancel))?.FullName;
    }
}
