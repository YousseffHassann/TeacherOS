using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLessonResourceWatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LessonResourceWatches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LessonResourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WatchedRangesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    WatchedSeconds = table.Column<double>(type: "float", nullable: false),
                    DurationSeconds = table.Column<double>(type: "float", nullable: false),
                    LastPositionSeconds = table.Column<double>(type: "float", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LessonResourceWatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LessonResourceWatches_LessonResources_LessonResourceId",
                        column: x => x.LessonResourceId,
                        principalTable: "LessonResources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LessonResourceWatches_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LessonResourceWatches_LessonResourceId_StudentId",
                table: "LessonResourceWatches",
                columns: new[] { "LessonResourceId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LessonResourceWatches_StudentId",
                table: "LessonResourceWatches",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonResourceWatches_TenantId",
                table: "LessonResourceWatches",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LessonResourceWatches");
        }
    }
}
