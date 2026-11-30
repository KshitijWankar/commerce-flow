using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommerceFlow.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase9CommerceNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CommerceNotices",
                schema: "notifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecipientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ResourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    State = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Audience = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    TraceParent = table.Column<string>(type: "nvarchar(55)", maxLength: 55, nullable: true),
                    Fingerprint = table.Column<string>(type: "char(64)", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReadAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    MailCompletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    DueAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LeaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LeaseUntilUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommerceNotices", x => x.Id);
                    table.CheckConstraint("CK_CommerceNotices_Attempts", "[Attempts] BETWEEN 0 AND 6");
                    table.CheckConstraint("CK_CommerceNotices_Lease", "([LeaseId] IS NULL AND [LeaseUntilUtc] IS NULL) OR ([LeaseId] IS NOT NULL AND [LeaseUntilUtc] IS NOT NULL)");
                    table.CheckConstraint("CK_CommerceNotices_Utc", "DATEPART(TZOFFSET,[OccurredAtUtc])=0 AND DATEPART(TZOFFSET,[DueAtUtc])=0 AND ([LeaseUntilUtc] IS NULL OR DATEPART(TZOFFSET,[LeaseUntilUtc])=0) AND ([ReadAtUtc] IS NULL OR DATEPART(TZOFFSET,[ReadAtUtc])=0) AND ([MailCompletedAtUtc] IS NULL OR DATEPART(TZOFFSET,[MailCompletedAtUtc])=0)");
                });

            migrationBuilder.CreateTable(name:"CommerceNoticeAudit",schema:"notifications",columns:table=>new{
                Id=table.Column<Guid>(type:"uniqueidentifier",nullable:false),NoticeId=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
                ActorId=table.Column<Guid>(type:"uniqueidentifier",nullable:true),Action=table.Column<string>(type:"nvarchar(32)",maxLength:32,nullable:false),
                AtUtc=table.Column<DateTimeOffset>(type:"datetimeoffset",nullable:false)
            },constraints:table=>{
                table.PrimaryKey("PK_CommerceNoticeAudit",x=>x.Id);
                table.ForeignKey(name:"FK_CommerceNoticeAudit_CommerceNotices_NoticeId",column:x=>x.NoticeId,principalSchema:"notifications",principalTable:"CommerceNotices",principalColumn:"Id",onDelete:ReferentialAction.Restrict);
            });
            migrationBuilder.CreateIndex(name:"IX_CommerceNoticeAudit_NoticeId_AtUtc",schema:"notifications",table:"CommerceNoticeAudit",columns:new[]{"NoticeId","AtUtc"});

            migrationBuilder.CreateTable(
                name: "CommerceNoticeReads",
                schema: "notifications",
                columns: table => new
                {
                    NoticeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReaderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommerceNoticeReads", x => new { x.NoticeId, x.ReaderId });
                    table.ForeignKey(
                        name: "FK_CommerceNoticeReads_CommerceNotices_NoticeId",
                        column: x => x.NoticeId,
                        principalSchema: "notifications",
                        principalTable: "CommerceNotices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CommerceNotices_MailCompletedAtUtc_DueAtUtc",
                schema: "notifications",
                table: "CommerceNotices",
                columns: new[] { "MailCompletedAtUtc", "DueAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CommerceNotices_RecipientId_Audience_OccurredAtUtc",
                schema: "notifications",
                table: "CommerceNotices",
                columns: new[] { "RecipientId", "Audience", "OccurredAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name:"CommerceNoticeAudit",schema:"notifications");
            migrationBuilder.DropTable(
                name: "CommerceNoticeReads",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "CommerceNotices",
                schema: "notifications");
        }
    }
}
