using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TeacherOS.Infrastructure.Persistence;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20260801120000_AddLessonSessions")]
public partial class AddLessonSessions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LessonSessions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                LessonId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                GroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                SessionDateUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LessonSessions", x => x.Id);
                table.ForeignKey("FK_LessonSessions_Groups_GroupId", x => x.GroupId, "Groups", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_LessonSessions_Lessons_LessonId", x => x.LessonId, "Lessons", "Id", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex("IX_LessonSessions_TenantId", "LessonSessions", "TenantId");
        migrationBuilder.CreateIndex("IX_LessonSessions_LessonId", "LessonSessions", "LessonId");
        migrationBuilder.CreateIndex("IX_LessonSessions_LessonId_GroupId", "LessonSessions", new[] { "LessonId", "GroupId" }, unique: true);

        // Preserve existing single-group lessons when upgrading.
        migrationBuilder.Sql("""
            INSERT INTO LessonSessions (Id, TenantId, LessonId, GroupId, SessionDateUtc, CreatedAtUtc)
            SELECT NEWID(), TenantId, Id, GroupId, LessonDateUtc, CreatedAtUtc
            FROM Lessons WHERE GroupId IS NOT NULL
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "LessonSessions");
}
