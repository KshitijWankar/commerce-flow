using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommerceFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReliableRecovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "QuarantinePublishedAtUtc",
                schema: "messaging",
                table: "Inbox",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReconciledAtUtc",
                schema: "ordering",
                table: "CheckoutSagas",
                type: "datetimeoffset",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "QuarantinePublishedAtUtc",
                schema: "messaging",
                table: "Inbox");

            migrationBuilder.DropColumn(
                name: "ReconciledAtUtc",
                schema: "ordering",
                table: "CheckoutSagas");
        }
    }
}
