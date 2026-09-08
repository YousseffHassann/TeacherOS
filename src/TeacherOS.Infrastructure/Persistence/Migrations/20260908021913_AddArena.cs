using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddArena : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Arenas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CourseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    JoinCode = table.Column<string>(type: "nvarchar(6)", maxLength: 6, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DefaultTimeLimitSeconds = table.Column<int>(type: "int", nullable: false),
                    CurrentQuestionIndex = table.Column<int>(type: "int", nullable: false),
                    QuestionStartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    QuestionEndsAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    HostUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FinishedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Arenas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Arenas_Courses_CourseId",
                        column: x => x.CourseId,
                        principalTable: "Courses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Arenas_Groups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "Groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StudentXpEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Points = table.Column<int>(type: "int", nullable: false),
                    ReferenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Label = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentXpEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StudentXpEvents_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ArenaPlayers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArenaId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    JoinedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Score = table.Column<int>(type: "int", nullable: false),
                    CorrectCount = table.Column<int>(type: "int", nullable: false),
                    AnsweredCount = table.Column<int>(type: "int", nullable: false),
                    CurrentStreak = table.Column<int>(type: "int", nullable: false),
                    BestStreak = table.Column<int>(type: "int", nullable: false),
                    FinalRank = table.Column<int>(type: "int", nullable: true),
                    XpAwarded = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArenaPlayers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ArenaPlayers_Arenas_ArenaId",
                        column: x => x.ArenaId,
                        principalTable: "Arenas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ArenaPlayers_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ArenaQuestions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArenaId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    QuestionType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    QuestionText = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    TimeLimitSeconds = table.Column<int>(type: "int", nullable: true),
                    Points = table.Column<int>(type: "int", nullable: false),
                    Explanation = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArenaQuestions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ArenaQuestions_Arenas_ArenaId",
                        column: x => x.ArenaId,
                        principalTable: "Arenas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ArenaAnswers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArenaPlayerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArenaQuestionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SelectedOptionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AnsweredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ResponseMs = table.Column<int>(type: "int", nullable: false),
                    IsCorrect = table.Column<bool>(type: "bit", nullable: false),
                    PointsAwarded = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArenaAnswers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ArenaAnswers_ArenaPlayers_ArenaPlayerId",
                        column: x => x.ArenaPlayerId,
                        principalTable: "ArenaPlayers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ArenaAnswers_ArenaQuestions_ArenaQuestionId",
                        column: x => x.ArenaQuestionId,
                        principalTable: "ArenaQuestions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ArenaOptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ArenaQuestionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OptionText = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    IsCorrect = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArenaOptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ArenaOptions_ArenaQuestions_ArenaQuestionId",
                        column: x => x.ArenaQuestionId,
                        principalTable: "ArenaQuestions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ArenaAnswers_ArenaPlayerId_ArenaQuestionId",
                table: "ArenaAnswers",
                columns: new[] { "ArenaPlayerId", "ArenaQuestionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ArenaAnswers_ArenaQuestionId",
                table: "ArenaAnswers",
                column: "ArenaQuestionId");

            migrationBuilder.CreateIndex(
                name: "IX_ArenaOptions_ArenaQuestionId",
                table: "ArenaOptions",
                column: "ArenaQuestionId");

            migrationBuilder.CreateIndex(
                name: "IX_ArenaPlayers_ArenaId_StudentId",
                table: "ArenaPlayers",
                columns: new[] { "ArenaId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ArenaPlayers_StudentId",
                table: "ArenaPlayers",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_ArenaPlayers_TenantId",
                table: "ArenaPlayers",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ArenaQuestions_ArenaId_SortOrder",
                table: "ArenaQuestions",
                columns: new[] { "ArenaId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Arenas_CourseId",
                table: "Arenas",
                column: "CourseId");

            migrationBuilder.CreateIndex(
                name: "IX_Arenas_GroupId",
                table: "Arenas",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_Arenas_TenantId",
                table: "Arenas",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Arenas_TenantId_JoinCode",
                table: "Arenas",
                columns: new[] { "TenantId", "JoinCode" });

            migrationBuilder.CreateIndex(
                name: "IX_Arenas_TenantId_Status",
                table: "Arenas",
                columns: new[] { "TenantId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentXpEvents_ReferenceId",
                table: "StudentXpEvents",
                column: "ReferenceId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentXpEvents_StudentId_CreatedAtUtc",
                table: "StudentXpEvents",
                columns: new[] { "StudentId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentXpEvents_TenantId",
                table: "StudentXpEvents",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ArenaAnswers");

            migrationBuilder.DropTable(
                name: "ArenaOptions");

            migrationBuilder.DropTable(
                name: "StudentXpEvents");

            migrationBuilder.DropTable(
                name: "ArenaPlayers");

            migrationBuilder.DropTable(
                name: "ArenaQuestions");

            migrationBuilder.DropTable(
                name: "Arenas");
        }
    }
}
