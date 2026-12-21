using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrustSign.Domain.Migrations
{
    /// <inheritdoc />
    public partial class AddExpiryReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "expired_notice_for",
                schema: "subscription",
                table: "subscriptions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "expiring_notice_for",
                schema: "subscription",
                table: "subscriptions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "due_reminder_sent_at",
                schema: "contract",
                table: "contracts",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "expired_notice_for",
                schema: "subscription",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "expiring_notice_for",
                schema: "subscription",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "due_reminder_sent_at",
                schema: "contract",
                table: "contracts");
        }
    }
}
