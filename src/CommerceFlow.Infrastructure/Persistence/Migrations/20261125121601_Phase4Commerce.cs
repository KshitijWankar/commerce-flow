using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommerceFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase4Commerce : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Reservations_Values",
                schema: "inventory",
                table: "InventoryReservations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Movements_Deltas",
                schema: "inventory",
                table: "InventoryMovements");

            migrationBuilder.EnsureSchema(
                name: "cart");

            migrationBuilder.EnsureSchema(
                name: "reliability");

            migrationBuilder.EnsureSchema(
                name: "payments");

            migrationBuilder.CreateTable(
                name: "CommerceOperations",
                schema: "reliability",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Operation = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Key = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false, collation: "Latin1_General_100_BIN2"),
                    RequestHash = table.Column<string>(type: "char(64)", nullable: false),
                    ResponseJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommerceOperations", x => x.Id);
                    table.CheckConstraint("CK_CommerceOperations_Utc", "DATEPART(TZOFFSET,[CreatedAtUtc]) = 0");
                    table.ForeignKey(
                        name: "FK_CommerceOperations_Orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "ordering",
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Payments",
                schema: "payments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "char(3)", nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payments", x => x.Id);
                    table.CheckConstraint("CK_Payments_Completion", "([State] = 0 AND [CompletedAtUtc] IS NULL) OR ([State] IN (1,2) AND [CompletedAtUtc] IS NOT NULL AND [CompletedAtUtc] >= [CreatedAtUtc])");
                    table.CheckConstraint("CK_Payments_Utc", "DATEPART(TZOFFSET,[CreatedAtUtc]) = 0 AND ([CompletedAtUtc] IS NULL OR DATEPART(TZOFFSET,[CompletedAtUtc]) = 0)");
                    table.CheckConstraint("CK_Payments_Values", "[Amount] >= 0 AND [Currency] = 'INR' AND [State] BETWEEN 0 AND 2");
                    table.ForeignKey(
                        name: "FK_Payments_Orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "ordering",
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ShoppingCarts",
                schema: "cart",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShoppingCarts", x => x.Id);
                    table.CheckConstraint("CK_Carts_Utc", "DATEPART(TZOFFSET,[UpdatedAtUtc]) = 0 AND DATEPART(TZOFFSET,[ExpiresAtUtc]) = 0 AND [ExpiresAtUtc] > [UpdatedAtUtc]");
                });

            migrationBuilder.CreateTable(
                name: "Refunds",
                schema: "payments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Refunds", x => x.Id);
                    table.CheckConstraint("CK_Refunds_Amount", "[Amount] >= 0");
                    table.CheckConstraint("CK_Refunds_Utc", "DATEPART(TZOFFSET,[CreatedAtUtc]) = 0");
                    table.ForeignKey(
                        name: "FK_Refunds_Orders_OrderId",
                        column: x => x.OrderId,
                        principalSchema: "ordering",
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Refunds_Payments_PaymentId",
                        column: x => x.PaymentId,
                        principalSchema: "payments",
                        principalTable: "Payments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CartItems",
                schema: "cart",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VariantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    CartId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CartItems", x => x.Id);
                    table.CheckConstraint("CK_CartItems_Quantity", "[Quantity] BETWEEN 1 AND 1000");
                    table.ForeignKey(
                        name: "FK_CartItems_ProductVariants_VariantId",
                        column: x => x.VariantId,
                        principalSchema: "catalog",
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CartItems_ShoppingCarts_CartId",
                        column: x => x.CartId,
                        principalSchema: "cart",
                        principalTable: "ShoppingCarts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Reservations_Values",
                schema: "inventory",
                table: "InventoryReservations",
                sql: "[Quantity] > 0 AND [Status] BETWEEN 0 AND 4 AND [ExpiresAtUtc] > [CreatedAtUtc]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Movements_Deltas",
                schema: "inventory",
                table: "InventoryMovements",
                sql: "([Kind] IN (0, 5) AND [AvailableDelta] >= 0 AND [ReservedDelta] = 0 AND [SoldDelta] = 0 AND [ReservationId] IS NULL AND [OrderId] IS NULL) OR ([Kind] = 6 AND [AvailableDelta] > 0 AND [ReservedDelta] = 0 AND [SoldDelta] = -[AvailableDelta] AND [ReservationId] IS NOT NULL AND [OrderId] IS NOT NULL AND [ActorId] IS NOT NULL AND [Reason] IS NOT NULL) OR ([Kind] BETWEEN 1 AND 4 AND [ReservationId] IS NOT NULL AND [OrderId] IS NOT NULL AND (([Kind] = 1 AND [AvailableDelta] < 0 AND [ReservedDelta] = -[AvailableDelta] AND [SoldDelta] = 0) OR ([Kind] = 2 AND [AvailableDelta] = 0 AND [ReservedDelta] < 0 AND [SoldDelta] = -[ReservedDelta]) OR ([Kind] IN (3, 4) AND [AvailableDelta] > 0 AND [ReservedDelta] = -[AvailableDelta] AND [SoldDelta] = 0)))");

            migrationBuilder.CreateIndex(
                name: "IX_CartItems_CartId_VariantId",
                schema: "cart",
                table: "CartItems",
                columns: new[] { "CartId", "VariantId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CartItems_VariantId",
                schema: "cart",
                table: "CartItems",
                column: "VariantId");

            migrationBuilder.CreateIndex(
                name: "IX_CommerceOperations_CustomerId_Operation_Key",
                schema: "reliability",
                table: "CommerceOperations",
                columns: new[] { "CustomerId", "Operation", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommerceOperations_OrderId",
                schema: "reliability",
                table: "CommerceOperations",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_OrderId",
                schema: "payments",
                table: "Payments",
                column: "OrderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Refunds_OrderId",
                schema: "payments",
                table: "Refunds",
                column: "OrderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Refunds_PaymentId",
                schema: "payments",
                table: "Refunds",
                column: "PaymentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingCarts_CustomerId",
                schema: "cart",
                table: "ShoppingCarts",
                column: "CustomerId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CartItems",
                schema: "cart");

            migrationBuilder.DropTable(
                name: "CommerceOperations",
                schema: "reliability");

            migrationBuilder.DropTable(
                name: "Refunds",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "ShoppingCarts",
                schema: "cart");

            migrationBuilder.DropTable(
                name: "Payments",
                schema: "payments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Reservations_Values",
                schema: "inventory",
                table: "InventoryReservations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Movements_Deltas",
                schema: "inventory",
                table: "InventoryMovements");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Reservations_Values",
                schema: "inventory",
                table: "InventoryReservations",
                sql: "[Quantity] > 0 AND [Status] BETWEEN 0 AND 3 AND [ExpiresAtUtc] > [CreatedAtUtc]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Movements_Deltas",
                schema: "inventory",
                table: "InventoryMovements",
                sql: "([Kind] IN (0, 5) AND [AvailableDelta] >= 0 AND [ReservedDelta] = 0 AND [SoldDelta] = 0 AND [ReservationId] IS NULL AND [OrderId] IS NULL) OR ([Kind] BETWEEN 1 AND 4 AND [ReservationId] IS NOT NULL AND [OrderId] IS NOT NULL AND (([Kind] = 1 AND [AvailableDelta] < 0 AND [ReservedDelta] = -[AvailableDelta] AND [SoldDelta] = 0) OR ([Kind] = 2 AND [AvailableDelta] = 0 AND [ReservedDelta] < 0 AND [SoldDelta] = -[ReservedDelta]) OR ([Kind] IN (3, 4) AND [AvailableDelta] > 0 AND [ReservedDelta] = -[AvailableDelta] AND [SoldDelta] = 0)))");
        }
    }
}
