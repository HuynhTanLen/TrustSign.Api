using Microsoft.AspNetCore.Mvc;
using TrustSign.Application.Modules.Pki;

namespace TrustSign.Api.Controllers.Pki;

/// <summary>Thông tin công khai của PKI nội bộ (F14).</summary>
[ApiController]
[Route("api/pki")]
public sealed class PkiController(IPkiService pki) : ControllerBase
{
    /// <summary>Chứng thư Root CA để cài vào Adobe Reader hoặc Windows làm gốc tin cậy, khi đó chữ ký Chữ Tín báo hợp lệ.</summary>
    [HttpGet("root-ca.cer")]
    public async Task<IActionResult> RootCertificate(CancellationToken cancel) =>
        File(await pki.GetRootCertificateAsync(cancel), "application/pkix-cert", "chu-tin-root-ca.cer");
}
