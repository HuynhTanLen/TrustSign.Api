namespace TrustSign.Common.Errors;

/// <summary>Danh mục lỗi nghiệp vụ của module Pki (F14).</summary>
public static class PkiErrors
{
    public static readonly Error CertificateNotFound =
        Error.NotFound("Pki.CertificateNotFound", "Không tìm thấy chứng thư với số serial này.");

    public static readonly Error RevokeReasonRequired =
        Error.Validation("Pki.RevokeReasonRequired", "Vui lòng nhập lý do thu hồi chứng thư.");
}
