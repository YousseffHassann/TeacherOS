using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMasteryTopics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "TopicId",
                table: "ExamQuestions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TopicId",
                table: "Assignments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TopicId",
                table: "ArenaQuestions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExamQuestions_TopicId",
                table: "ExamQuestions",
                column: "TopicId");

            migrationBuilder.CreateIndex(
                name: "IX_Assignments_TopicId",
                table: "Assignments",
                column: "TopicId");

            migrationBuilder.CreateIndex(
                name: "IX_ArenaQuestions_TopicId",
                table: "ArenaQuestions",
                column: "TopicId");

            migrationBuilder.AddForeignKey(
                name: "FK_ArenaQuestions_Topics_TopicId",
                table: "ArenaQuestions",
                column: "TopicId",
                principalTable: "Topics",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Assignments_Topics_TopicId",
                table: "Assignments",
                column: "TopicId",
                principalTable: "Topics",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExamQuestions_Topics_TopicId",
                table: "ExamQuestions",
                column: "TopicId",
                principalTable: "Topics",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ArenaQuestions_Topics_TopicId",
                table: "ArenaQuestions");

            migrationBuilder.DropForeignKey(
                name: "FK_Assignments_Topics_TopicId",
                table: "Assignments");

            migrationBuilder.DropForeignKey(
                name: "FK_ExamQuestions_Topics_TopicId",
                table: "ExamQuestions");

            migrationBuilder.DropIndex(
                name: "IX_ExamQuestions_TopicId",
                table: "ExamQuestions");

            migrationBuilder.DropIndex(
                name: "IX_Assignments_TopicId",
                table: "Assignments");

            migrationBuilder.DropIndex(
                name: "IX_ArenaQuestions_TopicId",
                table: "ArenaQuestions");

            migrationBuilder.DropColumn(
                name: "TopicId",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "TopicId",
                table: "Assignments");

            migrationBuilder.DropColumn(
                name: "TopicId",
                table: "ArenaQuestions");
        }
    }
}
