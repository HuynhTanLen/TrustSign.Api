using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrustSign.Domain.Migrations
{
    /// <inheritdoc />
    public partial class AddBusinessRegistration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "first_registered_on",
                schema: "identity",
                table: "tenants",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "license_issued_by",
                schema: "identity",
                table: "tenants",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "license_issued_on",
                schema: "identity",
                table: "tenants",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "first_registered_on",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "license_issued_by",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "license_issued_on",
                schema: "identity",
                table: "tenants");
        }
    }
}
