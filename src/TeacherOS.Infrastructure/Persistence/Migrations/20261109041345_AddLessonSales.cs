using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLessonSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "LessonId",
                table: "PaymentTransactions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LessonId",
                table: "PaymentIntents",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AccessDays",
                table: "Lessons",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AccessMode",
                table: "Lessons",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "Price",
                table: "Lessons",
                type: "decimal(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LessonCodes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LessonId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RedeemedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RedeemedByStudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LessonCodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LessonCodes_Lessons_LessonId",
                        column: x => x.LessonId,
                        principalTable: "Lessons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LessonCodes_Students_RedeemedByStudentId",
                        column: x => x.RedeemedByStudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LessonEnrollments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LessonId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Source = table.Column<int>(type: "int", nullable: false),
                    AmountPaid = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: true),
                    PaymentTransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LessonCodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EnrolledAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RevokedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LessonEnrollments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LessonEnrollments_LessonCodes_LessonCodeId",
                        column: x => x.LessonCodeId,
                        principalTable: "LessonCodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LessonEnrollments_Lessons_LessonId",
                        column: x => x.LessonId,
                        principalTable: "Lessons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LessonEnrollments_PaymentTransactions_PaymentTransactionId",
                        column: x => x.PaymentTransactionId,
                        principalTable: "PaymentTransactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LessonEnrollments_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTransactions_LessonId",
                table: "PaymentTransactions",
                column: "LessonId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentIntents_LessonId",
                table: "PaymentIntents",
                column: "LessonId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonCodes_LessonId",
                table: "LessonCodes",
                column: "LessonId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonCodes_RedeemedByStudentId",
                table: "LessonCodes",
                column: "RedeemedByStudentId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonCodes_TenantId_Code",
                table: "LessonCodes",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LessonEnrollments_LessonCodeId",
                table: "LessonEnrollments",
                column: "LessonCodeId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonEnrollments_LessonId_StudentId",
                table: "LessonEnrollments",
                columns: new[] { "LessonId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LessonEnrollments_PaymentTransactionId",
                table: "LessonEnrollments",
                column: "PaymentTransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonEnrollments_StudentId",
                table: "LessonEnrollments",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonEnrollments_TenantId",
                table: "LessonEnrollments",
                column: "TenantId");

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentIntents_Lessons_LessonId",
                table: "PaymentIntents",
                column: "LessonId",
                principalTable: "Lessons",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentTransactions_Lessons_LessonId",
                table: "PaymentTransactions",
                column: "LessonId",
                principalTable: "Lessons",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PaymentIntents_Lessons_LessonId",
                table: "PaymentIntents");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentTransactions_Lessons_LessonId",
                table: "PaymentTransactions");

            migrationBuilder.DropTable(
                name: "LessonEnrollments");

            migrationBuilder.DropTable(
                name: "LessonCodes");

            migrationBuilder.DropIndex(
                name: "IX_PaymentTransactions_LessonId",
                table: "PaymentTransactions");

            migrationBuilder.DropIndex(
                name: "IX_PaymentIntents_LessonId",
                table: "PaymentIntents");

            migrationBuilder.DropColumn(
                name: "LessonId",
                table: "PaymentTransactions");

            migrationBuilder.DropColumn(
                name: "LessonId",
                table: "PaymentIntents");

            migrationBuilder.DropColumn(
                name: "AccessDays",
                table: "Lessons");

            migrationBuilder.DropColumn(
                name: "AccessMode",
                table: "Lessons");

            migrationBuilder.DropColumn(
                name: "Price",
                table: "Lessons");
        }
    }
}
