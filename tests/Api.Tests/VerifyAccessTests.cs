using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using TrustSign.Api.Controllers.Contracts;

namespace TrustSign.Api.Tests;

public sealed class VerifyAccessTests
{
    // Người nhận file thường không có tài khoản (F12): xác minh theo file phải công khai, tra theo mã thì không.
    [Fact]
    public void Verify_file_is_public_but_lookup_by_code_is_not()
    {
        MethodInfo byFile = typeof(VerifyController).GetMethod(nameof(VerifyController.VerifyFile))!;
        MethodInfo byCode = typeof(VerifyController).GetMethod(nameof(VerifyController.VerifyByCode))!;

        Assert.NotNull(byFile.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.NotNull(byCode.GetCustomAttribute<AuthorizeAttribute>());
    }
}
