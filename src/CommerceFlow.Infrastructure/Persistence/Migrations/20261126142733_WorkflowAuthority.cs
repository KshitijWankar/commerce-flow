using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommerceFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WorkflowAuthority : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "InitiatorId",
                schema: "ordering",
                table: "CheckoutSagas",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OrderFacts",
                schema: "ordering",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    AtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderFacts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrderFacts_OrderId_OperationId_Kind",
                schema: "ordering",
                table: "OrderFacts",
                columns: new[] { "OrderId", "OperationId", "Kind" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_CheckoutSagas_Orders_Id",
                schema: "ordering",
                table: "CheckoutSagas",
                column: "Id",
                principalSchema: "ordering",
                principalTable: "Orders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CheckoutSagas_Orders_Id",
                schema: "ordering",
                table: "CheckoutSagas");

            migrationBuilder.DropTable(
                name: "OrderFacts",
                schema: "ordering");

            migrationBuilder.DropColumn(
                name: "InitiatorId",
                schema: "ordering",
                table: "CheckoutSagas");
        }
    }
}
