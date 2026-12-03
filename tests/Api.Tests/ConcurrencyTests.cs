
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using TrustSign.Api.Http;
using TrustSign.Domain.Entities.Contracts;
using TrustSign.Domain.Repositories;

namespace TrustSign.Api.Tests;

/// <summary>
/// Hai lần gửi ký cùng lúc: lần sau phải thua concurrency token (transaction rollback, hạn mức không bị trừ lần hai)
/// và API trả 409. Chạy thật với Postgres nằm ngoài bộ test; ở đây kiểm tra cấu hình model và cách đổi lỗi.
/// </summary>
public sealed class ConcurrencyTests
{
    [Fact]
    public void Contract_rows_use_the_postgres_xmin_column_as_concurrency_token()
    {
        using var db = new TrustSignDbContext(new DbContextOptionsBuilder<TrustSignDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=1")
            .UseSnakeCaseNamingConvention()
            .Options);

        IProperty token = Assert.Single(db.Model.FindEntityType(typeof(Contract))!.GetProperties(), p => p.IsConcurrencyToken);
        Assert.Equal("xmin", token.GetColumnName());
        Assert.Equal("xid", token.GetColumnType());
    }

    [Fact]
    public async Task Concurrency_conflict_becomes_a_409_problem_and_other_errors_pass_through()
    {
        ServiceProvider services = new ServiceCollection().AddLogging().AddApiProblemDetails().BuildServiceProvider();
        var handler = new ConcurrencyExceptionHandler(services.GetRequiredService<IProblemDetailsService>());
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();

        Assert.False(await handler.TryHandleAsync(context, new InvalidOperationException(), TestContext.Current.CancellationToken));
        Assert.False(await handler.TryHandleAsync(context, new DbUpdateException("other", new InvalidOperationException()), TestContext.Current.CancellationToken));
        var uniqueViolation = new DbUpdateException("dup", new Npgsql.PostgresException("dup", "ERROR", "ERROR", Npgsql.PostgresErrorCodes.UniqueViolation));
        Assert.True(await handler.TryHandleAsync(new DefaultHttpContext { RequestServices = services, Response = { Body = new MemoryStream() } }, uniqueViolation, TestContext.Current.CancellationToken));
        Assert.True(await handler.TryHandleAsync(context, new DbUpdateConcurrencyException("conflict"), TestContext.Current.CancellationToken));

        Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        string body = await new StreamReader(context.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Contains(ConcurrencyExceptionHandler.Code, body);
    }
}
