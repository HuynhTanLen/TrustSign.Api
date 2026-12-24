using System.Net;
using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TrustSign.Application.Modules.Contracts;
using TrustSign.Application.Modules.Media;
using TrustSign.Application.Modules.Notifications;
using TrustSign.Common;
using TrustSign.Common.Enums;
using TrustSign.Common.Errors;
using TrustSign.Domain.Entities.Contracts;
using TrustSign.Domain.Entities.Identity;
using TrustSign.Domain.IRepositories.Contracts;
using TrustSign.Domain.IRepositories.Identity;

namespace TrustSign.Application.Modules.Signing;

internal sealed class SigningSessionService(
    IContractRepository contracts,
    IContractService contractService,
    IMediaSigner mediaSigner,
    ITenantRepository tenants,
    IEmailSender emailSender,
    IMemoryCache cache,
    TimeProvider timeProvider,
    ILogger<SigningSessionService> logger) : ISigningSessionService
{
    private const int MaxOtpAttempts = 5;
    private static readonly TimeSpan OtpLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan VerifiedLifetime = TimeSpan.FromMinutes(30);

    public async Task<Result<SigningSessionDto>> GetSessionAsync(string token, CancellationToken cancel)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        Result<(Contract Contract, ContractSigner Signer)> found = await FindSignerAsync(token, now, cancel);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Contract contract, ContractSigner signer) = found.Value;

        Tenant? tenant = await tenants.FindByIdAsync(contract.TenantId, cancel);
        string senderCompany = tenant?.Name ?? "Doanh nghiệp đối tác";

        // Chỉ người ký có ô ký trên PDF; người duyệt và Cc không có (nên trang ký không bắt họ vẽ chữ ký).
        List<SigningFieldDto> fields = contract.Signers
            .Where(s => s.Role == RecipientRole.Signer)
            .OrderBy(s => s.SignOrder)
            .Select(s => new SigningFieldDto(s.SignOrder, s.FullName, s.Id == signer.Id, s.Status == SignerStatus.Signed))
            .ToList();

        return new SigningSessionDto(
            contract.Code,
            contract.Title,
            senderCompany,
            signer.FullName,
            MaskEmail(signer.Email),
            signer.SignOrder,
            contract.Signers.Count,
            DetermineState(contract, signer, IsOtpVerified(token), now),
            contract.DueAt,
            fields,
            mediaSigner.CreateDocumentUrl(contract.TenantId, contract.Id, now),
            signer.Role.ToString(),
            tenant?.VerificationStatus == TenantVerificationStatus.Verified,
            tenant?.VerificationStatus == TenantVerificationStatus.Verified ? tenant.TaxCode : null);
    }

    public async Task<Result<DateTimeOffset>> RequestOtpAsync(string token, CancellationToken cancel)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        Result<(Contract Contract, ContractSigner Signer)> found = await FindSignerAsync(token, now, cancel);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (Contract contract, ContractSigner signer) = found.Value;
        if (signer.Status != SignerStatus.Current)
        {
            return ContractErrors.NotSignerTurn;
        }

        string otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString("D6");
        cache.Set(OtpKey(token), otp, OtpLifetime);

        try
        {
            await emailSender.SendAsync(
                new EmailMessage(signer.Email, $"[Chữ Tín] Mã OTP ký hợp đồng {contract.Code}", BuildOtpEmail(signer, contract, otp)),
                cancel);
        }
        catch (Exception ex)
        {
            // Báo lỗi để người ký bấm gửi lại, thay vì chờ một mã không bao giờ tới.
            logger.LogWarning(ex, "Không thể gửi email OTP tới {Email}", signer.Email);
            return SigningErrors.OtpEmailFailed;
        }

        return now.Add(OtpLifetime);
    }

    public Result<OtpVerificationDto> VerifyOtp(string token, string? code)
    {
        if (!mediaSigner.TryValidateSigningToken(token, timeProvider.GetUtcNow(), out _, out _))
        {
            return SigningErrors.TokenInvalid;
        }

        string attemptsKey = AttemptsKey(token);
        int attemptsLeft = cache.GetOrCreate(attemptsKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = OtpLifetime;
            return MaxOtpAttempts;
        });

        if (attemptsLeft <= 0)
        {
            return new OtpVerificationDto(false, 0);
        }

        string otpKey = OtpKey(token);
        if (cache.TryGetValue(otpKey, out string? expectedOtp) &&
            string.Equals(expectedOtp, code?.Trim(), StringComparison.Ordinal))
        {
            cache.Remove(otpKey);
            cache.Remove(attemptsKey);
            cache.Set(VerifiedKey(token), true, VerifiedLifetime);
            return new OtpVerificationDto(true, MaxOtpAttempts);
        }

        attemptsLeft = Math.Max(0, attemptsLeft - 1);
        cache.Set(attemptsKey, attemptsLeft, OtpLifetime);
        return new OtpVerificationDto(false, attemptsLeft);
    }

    public async Task<Result> SignAsync(string token, string? signaturePng, bool agreed, CancellationToken cancel)
    {
        if (!mediaSigner.TryValidateSigningToken(token, timeProvider.GetUtcNow(), out Guid contractId, out Guid signerId))
        {
            return SigningErrors.TokenInvalid;
        }

        if (!IsOtpVerified(token))
        {
            return SigningErrors.OtpRequired;
        }

        // Giữ cờ đã xác thực OTP (tự hết sau 30 phút, xem VerifiedLifetime) để lần bấm ký thứ hai nhận về thành công thay vì bị đòi OTP.
        return await contractService.ProcessSignOrApproveAsync(contractId, signerId, signaturePng, agreed, cancel);
    }

    public async Task<Result> CoordinateAsync(string token, IReadOnlyList<SetSignerItemDto>? recipients, CancellationToken cancel)
    {
        if (!mediaSigner.TryValidateSigningToken(token, timeProvider.GetUtcNow(), out Guid contractId, out Guid signerId))
        {
            return SigningErrors.TokenInvalid;
        }

        if (!IsOtpVerified(token))
        {
            return SigningErrors.OtpRequired;
        }

        return await contractService.CoordinateAsync(contractId, signerId, recipients ?? [], cancel);
    }

    public async Task<Result> DeclineAsync(string token, string? reason, CancellationToken cancel)
    {
        if (!mediaSigner.TryValidateSigningToken(token, timeProvider.GetUtcNow(), out Guid contractId, out Guid signerId))
        {
            return SigningErrors.TokenInvalid;
        }

        // Từ chối kết thúc hợp đồng của cả các bên nên cần OTP như khi ký; chỉ có liên kết thì chưa đủ.
        if (!IsOtpVerified(token))
        {
            return SigningErrors.OtpRequired;
        }

        string finalReason =string.IsNullOrWhiteSpace(reason) ? "Người nhận từ chối ký hợp đồng" : reason.Trim();
        return await contractService.DeclineAsync(contractId, signerId, finalReason, cancel);
    }

    private async Task<Result<(Contract Contract, ContractSigner Signer)>> FindSignerAsync(
        string token,
        DateTimeOffset now,
        CancellationToken cancel)
    {
        if (!mediaSigner.TryValidateSigningToken(token, now, out Guid contractId, out Guid signerId))
        {
            return SigningErrors.TokenInvalid;
        }

        Contract? contract = await contracts.FindByIdAsync(contractId, cancel);
        if (contract is null)
        {
            return ContractErrors.ContractNotFound;
        }

        ContractSigner? signer = contract.Signers.FirstOrDefault(s => s.Id == signerId);
        if (signer is null)
        {
            return ContractErrors.SignerNotFound;
        }

        return (contract, signer);
    }

    /// <summary>
    /// Việc của chính người này luôn được báo trước (đã ký, đã từ chối) dù hợp đồng sau đó hoàn tất hay quá hạn;
    /// chỉ người còn việc phải làm mới thấy "Expired" khi hợp đồng đã đóng (hủy, hết hạn, người khác từ chối, quá hạn).
    /// </summary>
    internal static string DetermineState(Contract contract, ContractSigner signer, bool otpVerified, DateTimeOffset now)
    {
        if (signer.Status == SignerStatus.Signed)
        {
            return "Signed";
        }

        if (signer.Status == SignerStatus.Declined)
        {
            return "Declined";
        }

        bool pastDue = contract.DueAt.HasValue && now >= contract.DueAt.Value &&
            contract.Status is ContractStatus.Pending or ContractStatus.Signing;
        if (contract.Status is ContractStatus.Cancelled or ContractStatus.Expired or ContractStatus.Declined || pastDue)
        {
            return "Expired";
        }

        return signer.Status == SignerStatus.Current ? (otpVerified ? "ReadyToSign" : "AwaitingOtp") : "NotYourTurn";
    }

    private bool IsOtpVerified(string token) =>
        cache.TryGetValue(VerifiedKey(token), out bool verified) && verified;

    private static string OtpKey(string token) => $"signing_otp:{token.Trim()}";

    private static string VerifiedKey(string token) => $"signing_verified:{token.Trim()}";

    private static string AttemptsKey(string token) => $"signing_attempts:{token.Trim()}";

    private static string BuildOtpEmail(ContractSigner signer, Contract contract, string otp)
    {
        string safeSigner = WebUtility.HtmlEncode(signer.FullName);
        string safeTitle = WebUtility.HtmlEncode(contract.Title);
        return $"""
            <div style="font-family:'Segoe UI',Roboto,Arial,sans-serif;max-width:560px;margin:0 auto;color:#1f2328;line-height:1.6;">
              <h2 style="color:#1b3a5c;margin-bottom:12px;">Mã OTP xác nhận ký hợp đồng</h2>
              <p>Xin chào <strong>{safeSigner}</strong>,</p>
              <p>Mã xác thực giao dịch ký hợp đồng <strong>{safeTitle}</strong> (Mã: <code>{contract.Code}</code>) của bạn là:</p>
              <div style="font-size:28px;font-weight:700;letter-spacing:6px;color:#1f5fa8;padding:16px;background:#f0f4f8;text-align:center;border-radius:6px;margin:20px 0;">
                {otp}
              </div>
              <p style="font-size:12px;color:#5f6b7a;">Mã có hiệu lực trong 5 phút. Vui lòng không chia sẻ mã này cho bất kỳ ai.</p>
            </div>
            """;
    }

    internal static string MaskEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return string.Empty;
        int atIndex = email.IndexOf('@');
        if (atIndex <= 2) return "***" + email[Math.Max(0, atIndex)..];
        return email[..2] + "***" + email[atIndex..];
    }
}
