using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommerceFlow.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class NotificationDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "notifications");

            migrationBuilder.CreateTable(
                name: "DeliveryJobs",
                schema: "notifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Fingerprint = table.Column<string>(type: "char(64)", nullable: false),
                    ProtectedPayload = table.Column<string>(type: "nvarchar(max)", maxLength: 20000, nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    State = table.Column<int>(type: "int", nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LeaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LeaseUntilUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ErrorCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryJobs", x => x.Id);
                    table.CheckConstraint("CK_Jobs_Lease", "([State]=1 AND [LeaseId] IS NOT NULL AND [LeaseUntilUtc] IS NOT NULL) OR ([State]<>1 AND [LeaseId] IS NULL AND [LeaseUntilUtc] IS NULL)");
                    table.CheckConstraint("CK_Jobs_Payload", "([State] IN (0,1) AND [ProtectedPayload] IS NOT NULL) OR ([State] IN (2,3,4) AND [ProtectedPayload] IS NULL)");
                    table.CheckConstraint("CK_Jobs_State", "[State] BETWEEN 0 AND 4 AND [Attempts] BETWEEN 0 AND 3");
                    table.CheckConstraint("CK_Jobs_Utc", "DATEPART(TZOFFSET,[CreatedAtUtc])=0 AND DATEPART(TZOFFSET,[ExpiresAtUtc])=0 AND DATEPART(TZOFFSET,[NextAttemptAtUtc])=0 AND [ExpiresAtUtc]>[CreatedAtUtc] AND ([LeaseUntilUtc] IS NULL OR DATEPART(TZOFFSET,[LeaseUntilUtc])=0)");
                });

            migrationBuilder.CreateTable(
                name: "DeliveryAudit",
                schema: "notifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeliveryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Event = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Attempt = table.Column<int>(type: "int", nullable: false),
                    AtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryAudit", x => x.Id);
                    table.CheckConstraint("CK_Audit_Utc", "DATEPART(TZOFFSET,[AtUtc])=0");
                    table.ForeignKey(
                        name: "FK_DeliveryAudit_DeliveryJobs_DeliveryId",
                        column: x => x.DeliveryId,
                        principalSchema: "notifications",
                        principalTable: "DeliveryJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryAudit_DeliveryId_AtUtc",
                schema: "notifications",
                table: "DeliveryAudit",
                columns: new[] { "DeliveryId", "AtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryJobs_ExpiresAtUtc",
                schema: "notifications",
                table: "DeliveryJobs",
                column: "ExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryJobs_State_LeaseUntilUtc",
                schema: "notifications",
                table: "DeliveryJobs",
                columns: new[] { "State", "LeaseUntilUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryJobs_State_NextAttemptAtUtc",
                schema: "notifications",
                table: "DeliveryJobs",
                columns: new[] { "State", "NextAttemptAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeliveryAudit",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "DeliveryJobs",
                schema: "notifications");
        }
    }
}
