using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20270101220645_XpChallenges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "XpChallenges",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                GroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Title = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Reward = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                Target = table.Column<int>(type: "int", nullable: false),
                StartsAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                ClosedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_XpChallenges", x => x.Id);
                table.ForeignKey(
                    name: "FK_XpChallenges_Groups_GroupId",
                    column: x => x.GroupId,
                    principalTable: "Groups",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_XpChallenges_GroupId",
            table: "XpChallenges",
            column: "GroupId");

        migrationBuilder.CreateIndex(
            name: "IX_XpChallenges_TenantId_GroupId_StartsAtUtc",
            table: "XpChallenges",
            columns: new[] { "TenantId", "GroupId", "StartsAtUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "XpChallenges");
    }
}
