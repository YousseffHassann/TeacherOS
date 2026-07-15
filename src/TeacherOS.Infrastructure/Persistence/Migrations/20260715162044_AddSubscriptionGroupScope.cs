using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSubscriptionGroupScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "GroupId",
                table: "StudentSubscriptions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_StudentSubscriptions_GroupId",
                table: "StudentSubscriptions",
                column: "GroupId");

            migrationBuilder.AddForeignKey(
                name: "FK_StudentSubscriptions_Groups_GroupId",
                table: "StudentSubscriptions",
                column: "GroupId",
                principalTable: "Groups",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StudentSubscriptions_Groups_GroupId",
                table: "StudentSubscriptions");

            migrationBuilder.DropIndex(
                name: "IX_StudentSubscriptions_GroupId",
                table: "StudentSubscriptions");

            migrationBuilder.DropColumn(
                name: "GroupId",
                table: "StudentSubscriptions");
        }
    }
}
