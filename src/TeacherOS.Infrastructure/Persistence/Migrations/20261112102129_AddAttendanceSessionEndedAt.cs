using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAttendanceSessionEndedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "EndedAtUtc",
                table: "AttendanceSessions",
                type: "datetime2",
                nullable: true);

            // Sheets from before lessons could be ended count as closed as they stand: the
            // auto-end sweep must not go back through history marking students absent and
            // alerting parents about lessons long past. Sheets of the last four hours stay
            // open and end the normal way.
            migrationBuilder.Sql(
                """
                UPDATE AttendanceSessions SET EndedAtUtc = SessionDateUtc
                WHERE SessionDateUtc < DATEADD(hour, -4, SYSUTCDATETIME());
                """);

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceSessions_SessionDateUtc",
                table: "AttendanceSessions",
                column: "SessionDateUtc",
                filter: "[EndedAtUtc] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AttendanceSessions_SessionDateUtc",
                table: "AttendanceSessions");

            migrationBuilder.DropColumn(
                name: "EndedAtUtc",
                table: "AttendanceSessions");
        }
    }
}
