using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrustSign.Application.Modules.Contracts;
using TrustSign.Application.Modules.Media;
using TrustSign.Application.Modules.Notifications;
using TrustSign.Application.Modules.Signing;
using TrustSign.Common;
using TrustSign.Common.Enums;
using TrustSign.Common.Errors;
using TrustSign.Domain.Entities.Contracts;
using TrustSign.Domain.IRepositories.Contracts;

namespace TrustSign.Api.Tests;

public sealed class SigningSessionServiceTests
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly HmacMediaSigner _storage = new(Options.Create(new MediaOptions
    {
        StorageRootPath = Path.GetTempPath(),
        PublicApiBaseUrl = "http://localhost:5050",
        TokenSecret = "test_hmac_secret_key_for_document_tokens_2026",
        UrlLifetimeMinutes = 30
    }));

    // VerifyOtp và nhánh chặn của SignAsync chỉ chạm token + cache, nên các phụ thuộc khác để null.
    private SigningSessionService CreateService() =>
        new(null!, null!, _storage, null!, null!, _cache, TimeProvider.System, NullLogger<SigningSessionService>.Instance);

    private string NewToken() => ContractLinks.CreateSigningToken(_storage, Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow);

    [Fact]
    public void VerifyOtp_locks_after_five_wrong_codes_and_accepts_correct_code_before_that()
    {
        SigningSessionService service = CreateService();
        string token = NewToken();
        _cache.Set($"signing_otp:{token}", "123456");

        for (int expected = 4; expected >= 0; expected--)
        {
            Result<OtpVerificationDto> wrong = service.VerifyOtp(token, "000000");
            Assert.Equal(new OtpVerificationDto(false, expected), wrong.Value);
        }

        Assert.Equal(new OtpVerificationDto(false, 0), service.VerifyOtp(token, "123456").Value);

        string token2 = NewToken();
        _cache.Set($"signing_otp:{token2}", "654321");
        Assert.Equal(new OtpVerificationDto(true, 5), service.VerifyOtp(token2, " 654321 ").Value);
    }

    [Fact]
    public async Task Sign_requires_verified_otp_and_rejects_bad_token()
    {
        SigningSessionService service = CreateService();

        Result noOtp = await service.SignAsync(NewToken(), null, true, TestContext.Current.CancellationToken);
        Assert.Equal(SigningErrors.OtpRequired, noOtp.Error);

        Result badToken = await service.SignAsync("not-a-token", null, true, TestContext.Current.CancellationToken);
        Assert.Equal(SigningErrors.TokenInvalid, badToken.Error);
        Assert.Equal(SigningErrors.TokenInvalid, service.VerifyOtp("not-a-token", "1").Error);
    }

    [Fact]
    public async Task Decline_requires_verified_otp_so_the_link_alone_cannot_stop_a_contract()
    {
        int declined = 0;
        IContractService contractService = Stub.Create<IContractService>(new()
        {
            [nameof(IContractService.DeclineAsync)] = _ => { declined++; return Task.FromResult(Result.Success()); }
        });
        SigningSessionService service = new(null!, contractService, _storage, null!, null!, _cache, TimeProvider.System, NullLogger<SigningSessionService>.Instance);
        string token = NewToken();

        Result noOtp = await service.DeclineAsync(token, "Sai giá", TestContext.Current.CancellationToken);
        Assert.Equal(SigningErrors.OtpRequired, noOtp.Error);
        Assert.Equal(0, declined);

        _cache.Set($"signing_otp:{token}", "123456");
        Assert.True(service.VerifyOtp(token, "123456").Value.Verified);

        Assert.True((await service.DeclineAsync(token, "Sai giá", TestContext.Current.CancellationToken)).IsSuccess);
        Assert.Equal(1, declined);
    }

    [Fact]
    public async Task RequestOtp_reports_an_error_when_the_email_cannot_be_sent()
    {
        Contract contract = Contract.CreateDraft(
            Guid.NewGuid(), Guid.NewGuid(), "HD-S", "HĐ", null, "k", new string('a', 64), 100, Guid.NewGuid(), "A", DateTimeOffset.UtcNow).Value;
        contract.SetSigners([new ContractSignerSpec("Người 1", "n1@x.vn")], DateTimeOffset.UtcNow);
        contract.MarkSent(DateTimeOffset.UtcNow.AddDays(3), DateTimeOffset.UtcNow);
        IContractRepository contracts = Stub.Create<IContractRepository>(new()
        {
            [nameof(IContractRepository.FindByIdAsync)] = _ => Task.FromResult<Contract?>(contract)
        });
        bool smtpDown = true;
        IEmailSender emails = Stub.Create<IEmailSender>(new()
        {
            [nameof(IEmailSender.SendAsync)] = _ => smtpDown ? Task.FromException(new InvalidOperationException("SMTP down")) : Task.CompletedTask
        });
        SigningSessionService service = new(contracts, null!, _storage, null!, emails, _cache, TimeProvider.System, NullLogger<SigningSessionService>.Instance);
        string token = ContractLinks.CreateSigningToken(_storage, contract.Id, contract.Signers[0].Id, DateTimeOffset.UtcNow);

        Result<DateTimeOffset> failed = await service.RequestOtpAsync(token, TestContext.Current.CancellationToken);
        Assert.Equal(SigningErrors.OtpEmailFailed, failed.Error);

        smtpDown = false;
        Assert.True((await service.RequestOtpAsync(token, TestContext.Current.CancellationToken)).IsSuccess);
    }

    private static readonly DateTimeOffset Sent = new(2026, 11, 8, 9, 0, 0, TimeSpan.Zero);

    private static Contract SentContract(int signers = 2)
    {
        Contract c = Contract.CreateDraft(Guid.NewGuid(), Guid.NewGuid(), "HD-S", "HĐ", null, "k", new string('a', 64), 100, Guid.NewGuid(), "A", Sent).Value;
        c.SetSigners([.. Enumerable.Range(1, signers).Select(i => new ContractSignerSpec($"Người {i}", $"n{i}@x.vn"))], Sent);
        c.MarkSent(Sent.AddDays(3), Sent);
        return c;
    }

    [Fact]
    public void Completed_contract_still_tells_each_signer_they_signed_even_after_the_due_date()
    {
        Contract c = SentContract();
        c.SignOrApproveCurrent(c.Signers[0].Id, Sent);
        c.SignOrApproveCurrent(c.Signers[1].Id, Sent);
        DateTimeOffset afterDue = Sent.AddDays(10);

        Assert.Equal(ContractStatus.Completed, c.Status);
        Assert.All(c.Signers, s => Assert.Equal("Signed", SigningSessionService.DetermineState(c, s, otpVerified: true, afterDue)));
    }

    [Fact]
    public void Declined_contract_tells_the_decliner_Declined_and_everyone_else_Expired()
    {
        Contract c = SentContract(signers: 3);
        c.SignOrApproveCurrent(c.Signers[0].Id, Sent);
        c.DeclineCurrent(c.Signers[1].Id, "Sai giá", Sent);

        Assert.Equal("Signed", SigningSessionService.DetermineState(c, c.Signers[0], false, Sent));
        Assert.Equal("Declined", SigningSessionService.DetermineState(c, c.Signers[1], false, Sent));
        Assert.Equal("Expired", SigningSessionService.DetermineState(c, c.Signers[2], false, Sent));
    }

    [Fact]
    public void Open_contract_reports_turn_otp_and_overdue_state_per_signer()
    {
        Contract c = SentContract();

        Assert.Equal("AwaitingOtp", SigningSessionService.DetermineState(c, c.Signers[0], otpVerified: false, Sent));
        Assert.Equal("ReadyToSign", SigningSessionService.DetermineState(c, c.Signers[0], otpVerified: true, Sent));
        Assert.Equal("NotYourTurn", SigningSessionService.DetermineState(c, c.Signers[1], otpVerified: true, Sent));

        // Quá hạn nhưng tiến trình quét chưa đổi trạng thái: trang ký đã báo hết hạn và API cũng chặn ký.
        Assert.Equal("Expired", SigningSessionService.DetermineState(c, c.Signers[0], true, Sent.AddDays(3)));

        c.Cancel(Sent);
        Assert.Equal("Expired", SigningSessionService.DetermineState(c, c.Signers[0], true, Sent));
    }

    [Theory]
    [InlineData("nguyenvan@chutin.vn", "ng***@chutin.vn")]
    [InlineData("ab@x.vn", "***@x.vn")]
    [InlineData("", "")]
    public void MaskEmail_keeps_previous_format(string email, string masked) =>
        Assert.Equal(masked, SigningSessionService.MaskEmail(email));
}
