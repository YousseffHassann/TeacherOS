using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PerStudentPlatformPricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "MonthlyPriceEgp",
                table: "Tenants",
                newName: "PricePerStudentEgp");

            // The old column held a FLAT monthly fee (e.g. 500); carried over it would bill
            // 500 per student. Clear it so every center starts on the platform default
            // per-student price until an admin sets its own.
            migrationBuilder.Sql("UPDATE [Tenants] SET [PricePerStudentEgp] = NULL;");

            migrationBuilder.AddColumn<decimal>(
                name: "PricePerStudent",
                table: "PlatformPayments",
                type: "decimal(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StudentCount",
                table: "PlatformPayments",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PricePerStudent",
                table: "PlatformPayments");

            migrationBuilder.DropColumn(
                name: "StudentCount",
                table: "PlatformPayments");

            // Per-student prices are not flat monthly fees; fall back to the default on the way down too.
            migrationBuilder.Sql("UPDATE [Tenants] SET [PricePerStudentEgp] = NULL;");

            migrationBuilder.RenameColumn(
                name: "PricePerStudentEgp",
                table: "Tenants",
                newName: "MonthlyPriceEgp");
        }
    }
}
