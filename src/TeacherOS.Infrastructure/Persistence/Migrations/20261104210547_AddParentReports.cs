using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddParentReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ParentReportLanguage",
                table: "Tenants",
                type: "nvarchar(5)",
                maxLength: 5,
                nullable: false,
                defaultValue: "ar");

            migrationBuilder.AddColumn<bool>(
                name: "WeeklyParentReportsEnabled",
                table: "Tenants",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ParentReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Trigger = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Language = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: false),
                    Message = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    RecipientCount = table.Column<int>(type: "int", nullable: false),
                    SentByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ParentReports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ParentReports_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ParentReports_StudentId_SentAtUtc",
                table: "ParentReports",
                columns: new[] { "StudentId", "SentAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ParentReports_TenantId",
                table: "ParentReports",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ParentReports");

            migrationBuilder.DropColumn(
                name: "ParentReportLanguage",
                table: "Tenants");

            migrationBuilder.DropColumn(
                name: "WeeklyParentReportsEnabled",
                table: "Tenants");
        }
    }
}
