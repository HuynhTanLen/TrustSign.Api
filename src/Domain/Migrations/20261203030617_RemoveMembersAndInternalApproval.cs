using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrustSign.Domain.Migrations
{
    /// <inheritdoc />
    public partial class RemoveMembersAndInternalApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Mỗi doanh nghiệp chỉ còn một tài khoản: thành viên cũ mất quyền vào doanh nghiệp, tài khoản và hợp đồng của họ vẫn giữ.
            migrationBuilder.Sql("DELETE FROM identity.memberships WHERE role <> 'TenantOwner'");
            // Bỏ bước duyệt nội bộ: hợp đồng đang chờ duyệt quay về nháp để chủ doanh nghiệp tự gửi.
            migrationBuilder.Sql("UPDATE contract.contracts SET status = 'Draft' WHERE status = 'PendingApproval'");

            migrationBuilder.DropTable(
                name: "tenant_invitations",
                schema: "identity");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Thành viên và trạng thái chờ duyệt đã xóa không khôi phục được; Down chỉ dựng lại bảng rỗng.
            migrationBuilder.CreateTable(
                name: "tenant_invitations",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    invited_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    responded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    role = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tenant_invitations", x => x.id);
                    table.ForeignKey(
                        name: "fk_tenant_invitations_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "identity",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_tenant_invitations_users_invited_by_user_id",
                        column: x => x.invited_by_user_id,
                        principalSchema: "identity",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_tenant_invitations_invited_by_user_id",
                schema: "identity",
                table: "tenant_invitations",
                column: "invited_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_tenant_invitations_tenant_id_email",
                schema: "identity",
                table: "tenant_invitations",
                columns: new[] { "tenant_id", "email" });

            migrationBuilder.CreateIndex(
                name: "ix_tenant_invitations_token_hash",
                schema: "identity",
                table: "tenant_invitations",
                column: "token_hash",
                unique: true);
        }
    }
}
