using Microsoft.Extensions.DependencyInjection;

namespace TrustSign.Application.Modules.Pki;

/// <summary>
/// Module PKI (F14): Root CA và Issuing CA nội bộ, cấp chứng thư X.509 một lần cho mỗi lượt ký, thu hồi chứng thư,
/// đọc và kiểm chữ ký PAdES trong PDF (F12). Khóa bí mật của người ký không được lưu: ký xong là bỏ.
/// </summary>
public static class PkiModule
{
    public static IServiceCollection AddPkiModule(this IServiceCollection services)
    {
        services.AddSingleton<CaKeyCache>();
        services.AddScoped<InternalCertificateAuthority>();
        services.AddScoped<ISigningCertificateProvider, InternalCaSigningCertificateProvider>();
        services.AddScoped<IPdfSignatureVerifier, PdfSignatureVerifier>();
        services.AddScoped<IPkiService, PkiService>();
        return services;
    }
}
