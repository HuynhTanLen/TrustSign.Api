using Microsoft.EntityFrameworkCore.Migrations.Operations;
using TrustSign.Domain.Migrations;

namespace TrustSign.Api.Tests;

/// <summary>Mỗi doanh nghiệp chỉ còn một tài khoản: dữ liệu thành viên, lời mời và hợp đồng chờ duyệt cũ phải được dọn.</summary>
public sealed class RemoveMembersMigrationTests
{
    [Fact]
    public void Up_removes_members_invitations_and_pending_approval()
    {
        var migration = new RemoveMembersAndInternalApproval { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        IReadOnlyList<MigrationOperation> up = migration.UpOperations;
        string sql = string.Join("\n", up.OfType<SqlOperation>().Select(o => o.Sql));

        // Tài khoản của thành viên cũ vẫn còn, chỉ mất quyền vào doanh nghiệp.
        Assert.Contains("DELETE FROM identity.memberships WHERE role <> 'TenantOwner'", sql);
        Assert.Contains("UPDATE contract.contracts SET status = 'Draft' WHERE status = 'PendingApproval'", sql);
        Assert.Contains(up.OfType<DropTableOperation>(), o => o is { Name: "tenant_invitations", Schema: "identity" });
    }
}
