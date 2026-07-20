using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentTransactionRevenueIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_PaymentTransactions_TenantId_PaymentDateUtc",
                table: "PaymentTransactions",
                columns: new[] { "TenantId", "PaymentDateUtc" })
                .Annotation("SqlServer:Include", new[] { "Amount", "PaymentIntentId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PaymentTransactions_TenantId_PaymentDateUtc",
                table: "PaymentTransactions");
        }
    }
}
