using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVideoViewLimits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LastViewAtUtc",
                table: "LessonResourceWatches",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ViewCount",
                table: "LessonResourceWatches",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MaxViews",
                table: "LessonResources",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastViewAtUtc",
                table: "LessonResourceWatches");

            migrationBuilder.DropColumn(
                name: "ViewCount",
                table: "LessonResourceWatches");

            migrationBuilder.DropColumn(
                name: "MaxViews",
                table: "LessonResources");
        }
    }
}
