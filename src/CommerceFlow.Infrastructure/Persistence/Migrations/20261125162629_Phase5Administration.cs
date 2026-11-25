using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommerceFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase5Administration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Movements_Deltas",
                schema: "inventory",
                table: "InventoryMovements");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Movements_Deltas",
                schema: "inventory",
                table: "InventoryMovements",
                sql: "([Kind] IN (0, 5) AND [AvailableDelta] >= 0 AND [ReservedDelta] = 0 AND [SoldDelta] = 0 AND [ReservationId] IS NULL AND [OrderId] IS NULL) OR ([Kind] = 7 AND [AvailableDelta] <> 0 AND [ReservedDelta] = 0 AND [SoldDelta] = 0 AND [ReservationId] IS NULL AND [OrderId] IS NULL AND [ActorId] IS NOT NULL AND [Reason] IS NOT NULL AND LEN(LTRIM(RTRIM([Reason]))) > 0) OR ([Kind] = 6 AND [AvailableDelta] > 0 AND [ReservedDelta] = 0 AND [SoldDelta] = -[AvailableDelta] AND [ReservationId] IS NOT NULL AND [OrderId] IS NOT NULL AND [ActorId] IS NOT NULL AND [Reason] IS NOT NULL) OR ([Kind] BETWEEN 1 AND 4 AND [ReservationId] IS NOT NULL AND [OrderId] IS NOT NULL AND (([Kind] = 1 AND [AvailableDelta] < 0 AND [ReservedDelta] = -[AvailableDelta] AND [SoldDelta] = 0) OR ([Kind] = 2 AND [AvailableDelta] = 0 AND [ReservedDelta] < 0 AND [SoldDelta] = -[ReservedDelta]) OR ([Kind] IN (3, 4) AND [AvailableDelta] > 0 AND [ReservedDelta] = -[AvailableDelta] AND [SoldDelta] = 0)))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Movements_Deltas",
                schema: "inventory",
                table: "InventoryMovements");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Movements_Deltas",
                schema: "inventory",
                table: "InventoryMovements",
                sql: "([Kind] IN (0, 5) AND [AvailableDelta] >= 0 AND [ReservedDelta] = 0 AND [SoldDelta] = 0 AND [ReservationId] IS NULL AND [OrderId] IS NULL) OR ([Kind] = 6 AND [AvailableDelta] > 0 AND [ReservedDelta] = 0 AND [SoldDelta] = -[AvailableDelta] AND [ReservationId] IS NOT NULL AND [OrderId] IS NOT NULL AND [ActorId] IS NOT NULL AND [Reason] IS NOT NULL) OR ([Kind] BETWEEN 1 AND 4 AND [ReservationId] IS NOT NULL AND [OrderId] IS NOT NULL AND (([Kind] = 1 AND [AvailableDelta] < 0 AND [ReservedDelta] = -[AvailableDelta] AND [SoldDelta] = 0) OR ([Kind] = 2 AND [AvailableDelta] = 0 AND [ReservedDelta] < 0 AND [SoldDelta] = -[ReservedDelta]) OR ([Kind] IN (3, 4) AND [AvailableDelta] > 0 AND [ReservedDelta] = -[AvailableDelta] AND [SoldDelta] = 0)))");
        }
    }
}
