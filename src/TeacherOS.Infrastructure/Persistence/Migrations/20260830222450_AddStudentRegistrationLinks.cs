using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStudentRegistrationLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "RegistrationLinkId",
                table: "Students",
                type: "uniqueidentifier",
                nullable: true);

            // Every pre-existing student was teacher-created, i.e. Approved. An empty-string
            // default would break the string→enum conversion on the first read.
            migrationBuilder.AddColumn<string>(
                name: "RegistrationStatus",
                table: "Students",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Approved");

            migrationBuilder.CreateTable(
                name: "StudentRegistrationLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Token = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    GradeLevel = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    GroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    MaxUses = table.Column<int>(type: "int", nullable: true),
                    UsesCount = table.Column<int>(type: "int", nullable: false),
                    IsRevoked = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentRegistrationLinks", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Students_TenantId_RegistrationStatus",
                table: "Students",
                columns: new[] { "TenantId", "RegistrationStatus" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentRegistrationLinks_TenantId",
                table: "StudentRegistrationLinks",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentRegistrationLinks_Token",
                table: "StudentRegistrationLinks",
                column: "Token",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StudentRegistrationLinks");

            migrationBuilder.DropIndex(
                name: "IX_Students_TenantId_RegistrationStatus",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "RegistrationLinkId",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "RegistrationStatus",
                table: "Students");
        }
    }
}
