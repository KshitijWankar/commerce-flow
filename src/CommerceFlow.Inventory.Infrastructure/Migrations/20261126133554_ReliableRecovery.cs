using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommerceFlow.Inventory.Infrastructure.Migrations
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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "QuarantinePublishedAtUtc",
                schema: "messaging",
                table: "Inbox");
        }
    }
}
