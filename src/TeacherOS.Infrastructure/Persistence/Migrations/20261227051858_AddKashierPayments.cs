using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261227051858_AddKashierPayments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "KioskCode",
            table: "PaymentIntents",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "KioskCodeExpiresAtUtc",
            table: "PaymentIntents",
            type: "datetime2",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "LastInquiryAtUtc",
            table: "PaymentIntents",
            type: "datetime2",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "KashierAccounts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Environment = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                MerchantId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                SecretKeyEncrypted = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: true),
                ApiKeyEncrypted = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: true),
                SecretKeyLast4 = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: true),
                ApiKeyLast4 = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: true),
                CardEnabled = table.Column<bool>(type: "bit", nullable: false),
                WalletEnabled = table.Column<bool>(type: "bit", nullable: false),
                KioskEnabled = table.Column<bool>(type: "bit", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_KashierAccounts", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_KashierAccounts_TenantId_Environment",
            table: "KashierAccounts",
            columns: new[] { "TenantId", "Environment" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "KashierAccounts");

        migrationBuilder.DropColumn(
            name: "KioskCode",
            table: "PaymentIntents");

        migrationBuilder.DropColumn(
            name: "KioskCodeExpiresAtUtc",
            table: "PaymentIntents");

        migrationBuilder.DropColumn(
            name: "LastInquiryAtUtc",
            table: "PaymentIntents");
    }
}
