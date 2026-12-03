using Microsoft.Extensions.Options;
using TrustSign.Application.Modules.Identity;
using TrustSign.Domain.Entities.Identity;
using TrustSign.Domain.IRepositories.Identity;

namespace TrustSign.Api.Tests;

/// <summary>Cờ Ekyc:Required: bật thì chưa eKYC là chưa xác minh; tắt (chỉ để thử luồng) thì coi như đã xác minh.</summary>
public sealed class EkycRequiredSwitchTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 9, 0, 0, TimeSpan.Zero);

    private static IdentityVerifiedChecker Checker(bool required, User user) =>
        new(
            Stub.Create<IIdentityVerificationRepository>([]),
            Stub.Create<IUserRepository>(new() { [nameof(IUserRepository.FindByIdAsync)] = _ => Task.FromResult<User?>(user) }),
            Options.Create(new EkycOptions { Required = required }));

    [Fact]
    public async Task Without_ekyc_the_user_is_unverified_when_required_and_verified_with_account_name_when_switched_off()
    {
        User user = User.Register("a@chutin.vn", "Lên Huỳnh Tấn", "hash", Now);

        IdentityVerifiedChecker required = Checker(true, user);
        Assert.False(await required.IsVerifiedAsync(user.Id, TestContext.Current.CancellationToken));
        Assert.Null(await required.GetVerifiedFullNameAsync(user.Id, TestContext.Current.CancellationToken));

        IdentityVerifiedChecker off = Checker(false, user);
        Assert.True(await off.IsVerifiedAsync(user.Id, TestContext.Current.CancellationToken));
        Assert.Equal("Lên Huỳnh Tấn", await off.GetVerifiedFullNameAsync(user.Id, TestContext.Current.CancellationToken));
    }
}
