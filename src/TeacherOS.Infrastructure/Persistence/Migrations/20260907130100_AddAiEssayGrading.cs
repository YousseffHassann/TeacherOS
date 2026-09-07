using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAiEssayGrading : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "CorrectAnswer",
                table: "ExamQuestions",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(1000)",
                oldMaxLength: 1000,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AiFeedback",
                table: "ExamAnswers",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AiGradedAtUtc",
                table: "ExamAnswers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AiModelName",
                table: "ExamAnswers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AiSuggestedPoints",
                table: "ExamAnswers",
                type: "decimal(9,2)",
                precision: 9,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GradedBy",
                table: "ExamAnswers",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AiFeedback",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "AiGradedAtUtc",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "AiModelName",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "AiSuggestedPoints",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "GradedBy",
                table: "ExamAnswers");

            migrationBuilder.AlterColumn<string>(
                name: "CorrectAnswer",
                table: "ExamQuestions",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(4000)",
                oldMaxLength: 4000,
                oldNullable: true);
        }
    }
}
