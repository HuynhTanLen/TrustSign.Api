using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace TrustSign.Api.Http;

/// <summary>
/// Hai thao tác cùng sửa một bản ghi (ví dụ bấm gửi ký hai lần cùng lúc): lần sau thua concurrency token, hoặc thua chỉ mục
/// unique (chuỗi băm nhật ký, mã số thuế...) vì dịch vụ đã kiểm trùng trước nên trùng ở DB chỉ còn là thua cuộc đua.
/// Transaction đã rollback, nên trả 409 để người dùng tải lại thay vì 500.
/// </summary>
public sealed class ConcurrencyExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public const string Code = "Common.ConcurrencyConflict";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not (DbUpdateConcurrencyException or DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }))
        {
            return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status409Conflict;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Detail = "Dữ liệu vừa được thay đổi bởi một thao tác khác. Vui lòng tải lại trang rồi thử lại.",
                Extensions = { ["code"] = Code },
            },
        });
    }
}
