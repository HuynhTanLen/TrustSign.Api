using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TrustSign.Api.Http;
using TrustSign.Api.Security;
using TrustSign.Application.Modules.Signing;
using TrustSign.Common;
using TrustSign.Common.Errors;

namespace TrustSign.Api.Controllers.Signing;

/// <summary>Chữ ký mẫu của tài khoản đang đăng nhập (F27); không gắn với doanh nghiệp.</summary>
[ApiController]
[Route("api/signatures")]
[Authorize]
public sealed class SavedSignaturesController(ISavedSignatureService service) : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> List(CancellationToken cancel) =>
        AsUserAsync(async userId => Ok(await service.ListAsync(userId, cancel)));

    [HttpPost]
    public Task<IActionResult> Create([FromBody] CreateSavedSignatureRequestDto request, CancellationToken cancel) =>
        AsUserAsync(async userId =>
        {
            Result<SavedSignatureDto> result = await service.CreateAsync(userId, request, cancel);
            return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : this.ToProblem(result.Error);
        });

    [HttpPut("{id:guid}/default")]
    public Task<IActionResult> SetDefault(Guid id, CancellationToken cancel) =>
        AsUserAsync(async userId => ToNoContent(await service.SetDefaultAsync(userId, id, cancel)));

    [HttpDelete("{id:guid}")]
    public Task<IActionResult> Delete(Guid id, CancellationToken cancel) =>
        AsUserAsync(async userId => ToNoContent(await service.DeleteAsync(userId, id, cancel)));

    private IActionResult ToNoContent(Result result) => result.IsSuccess ? NoContent() : this.ToProblem(result.Error);

    private async Task<IActionResult> AsUserAsync(Func<Guid, Task<IActionResult>> action) =>
        User.GetUserId() is { } userId ? await action(userId) : this.ToProblem(IdentityErrors.SessionInvalid);
}
