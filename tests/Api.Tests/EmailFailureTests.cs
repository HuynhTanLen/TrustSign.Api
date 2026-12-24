using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrustSign.Application.Modules.Contracts;
using TrustSign.Application.Modules.Media;
using TrustSign.Application.Modules.Notifications;

namespace TrustSign.Api.Tests;

public sealed class EmailFailureTests
{
    [Fact]
    public async Task Smtp_sender_reports_failure_to_its_caller()
    {
        SmtpEmailSender sender = new(
            Options.Create(new SmtpOptions { Host = "127.0.0.1", Port = 1 }),
            NullLogger<SmtpEmailSender>.Instance);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            sender.SendAsync(new EmailMessage("a@b.vn", "s", "<p/>"), CancellationToken.None));
    }

    [Theory]
    [InlineData(14, 13, true)] // hạn ký 14 ngày: ngày thứ 13 vẫn mở được
    [InlineData(14, 15, false)]
    [InlineData(2, 6, true)] // hạn ngắn: vẫn giữ tối thiểu 7 ngày để xem được kết quả
    public void Signing_link_lasts_until_due_date_and_at_least_seven_days(int dueInDays, int openAfterDays, bool valid)
    {
        HmacMediaSigner signer = new(Options.Create(new MediaOptions()));
        DateTimeOffset now = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);

        string token = signer.CreateSigningToken(Guid.NewGuid(), Guid.NewGuid(), now, now.AddDays(dueInDays));

        Assert.Equal(valid, signer.TryValidateSigningToken(token, now.AddDays(openAfterDays), out _, out _));
    }
}
