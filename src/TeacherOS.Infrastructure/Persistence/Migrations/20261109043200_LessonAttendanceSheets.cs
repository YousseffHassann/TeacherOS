using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LessonAttendanceSheets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "GroupId",
                table: "AttendanceSessions",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<Guid>(
                name: "GroupId",
                table: "AttendanceRecords",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ViaLessonEnrollment",
                table: "AttendanceRecords",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Every existing mark was taken on a group sheet: it was attended through that group.
            migrationBuilder.Sql(
                "UPDATE r SET r.GroupId = s.GroupId FROM AttendanceRecords r " +
                "INNER JOIN AttendanceSessions s ON s.Id = r.AttendanceSessionId WHERE r.GroupId IS NULL;");

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceSessions_LessonId_SessionDateUtc",
                table: "AttendanceSessions",
                columns: new[] { "LessonId", "SessionDateUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceRecords_GroupId",
                table: "AttendanceRecords",
                column: "GroupId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AttendanceSessions_LessonId_SessionDateUtc",
                table: "AttendanceSessions");

            migrationBuilder.DropIndex(
                name: "IX_AttendanceRecords_GroupId",
                table: "AttendanceRecords");

            migrationBuilder.DropColumn(
                name: "GroupId",
                table: "AttendanceRecords");

            migrationBuilder.DropColumn(
                name: "ViaLessonEnrollment",
                table: "AttendanceRecords");

            migrationBuilder.AlterColumn<Guid>(
                name: "GroupId",
                table: "AttendanceSessions",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);
        }
    }
}
