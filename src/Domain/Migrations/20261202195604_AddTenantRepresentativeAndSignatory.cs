using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrustSign.Domain.Migrations
{
    /// <inheritdoc />
    public partial class AddTenantRepresentativeAndSignatory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "representative_email",
                schema: "identity",
                table: "tenants",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "signatory_authorization",
                schema: "identity",
                table: "tenants",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "signatory_email",
                schema: "identity",
                table: "tenants",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "signatory_name",
                schema: "identity",
                table: "tenants",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "signatory_same_as_representative",
                schema: "identity",
                table: "tenants",
                type: "boolean",
                nullable: false,
                defaultValue: true); // Doanh nghiệp đã có: người ký mặc định là người đại diện.

            migrationBuilder.AddColumn<string>(
                name: "signatory_title",
                schema: "identity",
                table: "tenants",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "representative_email",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "signatory_authorization",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "signatory_email",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "signatory_name",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "signatory_same_as_representative",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "signatory_title",
                schema: "identity",
                table: "tenants");
        }
    }
}
