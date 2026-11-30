using Microsoft.EntityFrameworkCore.Migrations;
#nullable disable
namespace CommerceFlow.Infrastructure.Persistence.Migrations;
public partial class Phase9CacheAndNotificationIntents:Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name:"CacheRevision",schema:"catalog",columns:table=>new{
            Id=table.Column<int>(type:"int",nullable:false),Generation=table.Column<long>(type:"bigint",nullable:false)
        },constraints:table=>{table.PrimaryKey("PK_CacheRevision",x=>x.Id);table.CheckConstraint("CK_CacheRevision","[Id]=1 AND [Generation]>=0");});
        migrationBuilder.InsertData(schema:"catalog",table:"CacheRevision",columns:new[]{"Id","Generation"},values:new object[]{1,0L});
        migrationBuilder.CreateTable(name:"NotificationIntents",schema:"messaging",columns:table=>new{
            Id=table.Column<Guid>(type:"uniqueidentifier",nullable:false),RecipientId=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
            ResourceId=table.Column<Guid>(type:"uniqueidentifier",nullable:false),Kind=table.Column<string>(type:"nvarchar(32)",maxLength:32,nullable:false),
            State=table.Column<string>(type:"nvarchar(32)",maxLength:32,nullable:false),Audience=table.Column<string>(type:"nvarchar(20)",maxLength:20,nullable:false),
            TraceParent=table.Column<string>(type:"nvarchar(55)",maxLength:55,nullable:true),OccurredAtUtc=table.Column<DateTimeOffset>(type:"datetimeoffset",nullable:false),
            Attempts=table.Column<int>(type:"int",nullable:false),DueAtUtc=table.Column<DateTimeOffset>(type:"datetimeoffset",nullable:false),
            LeaseId=table.Column<Guid>(type:"uniqueidentifier",nullable:true),LeaseUntilUtc=table.Column<DateTimeOffset>(type:"datetimeoffset",nullable:true),
            AcceptedAtUtc=table.Column<DateTimeOffset>(type:"datetimeoffset",nullable:true),RowVersion=table.Column<byte[]>(type:"rowversion",rowVersion:true,nullable:true)
        },constraints:table=>{
            table.PrimaryKey("PK_NotificationIntents",x=>x.Id);
            table.CheckConstraint("CK_NoticeIntent_Attempts","[Attempts] BETWEEN 0 AND 6");
            table.CheckConstraint("CK_NoticeIntent_Lease","([LeaseId] IS NULL AND [LeaseUntilUtc] IS NULL) OR ([LeaseId] IS NOT NULL AND [LeaseUntilUtc] IS NOT NULL)");
            table.CheckConstraint("CK_NoticeIntent_Utc","DATEPART(TZOFFSET,[OccurredAtUtc])=0 AND DATEPART(TZOFFSET,[DueAtUtc])=0 AND ([LeaseUntilUtc] IS NULL OR DATEPART(TZOFFSET,[LeaseUntilUtc])=0) AND ([AcceptedAtUtc] IS NULL OR DATEPART(TZOFFSET,[AcceptedAtUtc])=0)");
        });
        migrationBuilder.CreateIndex(name:"IX_NotificationIntents_AcceptedAtUtc_DueAtUtc",schema:"messaging",table:"NotificationIntents",columns:new[]{"AcceptedAtUtc","DueAtUtc"});
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name:"NotificationIntents",schema:"messaging");
        migrationBuilder.DropTable(name:"CacheRevision",schema:"catalog");
    }
}
