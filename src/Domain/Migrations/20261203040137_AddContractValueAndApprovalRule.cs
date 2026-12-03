using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrustSign.Domain.Migrations
{
    /// <inheritdoc />
    public partial class AddContractValueAndApprovalRule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "approval_threshold",
                schema: "identity",
                table: "tenants",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "approvers",
                schema: "identity",
                table: "tenants",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<long>(
                name: "contract_value",
                schema: "contract",
                table: "contracts",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "approval_threshold",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "approvers",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "contract_value",
                schema: "contract",
                table: "contracts");
        }
    }
}
