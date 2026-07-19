using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeacherOS.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOnlinePayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "StudentParents",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // StudentParent is now ITenantOwned, so the global tenant query filter applies. Backfill
            // TenantId from each link's student, or existing links would fall outside every tenant's
            // scope and vanish from the app. (Student and Parent of a link share the same tenant.)
            migrationBuilder.Sql(@"
                UPDATE sp
                SET sp.TenantId = s.TenantId
                FROM StudentParents sp
                INNER JOIN Students s ON s.Id = sp.StudentId;");

            migrationBuilder.AddColumn<string>(
                name: "GatewayTransactionId",
                table: "PaymentTransactions",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PaymentIntentId",
                table: "PaymentTransactions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DataProtectionKeys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FriendlyName = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Xml = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataProtectionKeys", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PaymentIntents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentSubscriptionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SpecialReference = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    GatewayIntentionId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    GatewayOrderId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false),
                    IntendedAmountCents = table.Column<long>(type: "bigint", nullable: false),
                    CurrencyCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Environment = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Method = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ClientSecretExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PaidAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FailureReason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    PaymentTransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentIntents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PaymentIntents_StudentSubscriptions_StudentSubscriptionId",
                        column: x => x.StudentSubscriptionId,
                        principalTable: "StudentSubscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentIntents_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PaymobAccounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Environment = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    PublicKey = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SecretKeyEncrypted = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: true),
                    HmacSecretEncrypted = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: true),
                    PreviousHmacSecretEncrypted = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: true),
                    PreviousHmacValidUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SecretKeyLast4 = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: true),
                    HmacSecretLast4 = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: true),
                    CardIntegrationId = table.Column<int>(type: "int", nullable: true),
                    WalletIntegrationId = table.Column<int>(type: "int", nullable: true),
                    InstaPayIntegrationId = table.Column<int>(type: "int", nullable: true),
                    MeezaIntegrationId = table.Column<int>(type: "int", nullable: true),
                    WebhookRouteToken = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LastValidatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastValidationResult = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymobAccounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PaymentGatewayEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentIntentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Provider = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    GatewayTransactionId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    GatewayOrderId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RawType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    PayloadHash = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    HmacValid = table.Column<bool>(type: "bit", nullable: false),
                    Success = table.Column<bool>(type: "bit", nullable: false),
                    Pending = table.Column<bool>(type: "bit", nullable: false),
                    IsRefunded = table.Column<bool>(type: "bit", nullable: false),
                    IsVoided = table.Column<bool>(type: "bit", nullable: false),
                    AmountCents = table.Column<long>(type: "bigint", nullable: false),
                    CurrencyCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: true),
                    Outcome = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ResultingPaymentTransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReceivedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ProcessedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentGatewayEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PaymentGatewayEvents_PaymentIntents_PaymentIntentId",
                        column: x => x.PaymentIntentId,
                        principalTable: "PaymentIntents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StudentParents_TenantId",
                table: "StudentParents",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTransactions_GatewayTransactionId",
                table: "PaymentTransactions",
                column: "GatewayTransactionId",
                unique: true,
                filter: "[GatewayTransactionId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTransactions_PaymentIntentId",
                table: "PaymentTransactions",
                column: "PaymentIntentId",
                unique: true,
                filter: "[PaymentIntentId] IS NOT NULL AND [Amount] > 0");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentGatewayEvents_PaymentIntentId",
                table: "PaymentGatewayEvents",
                column: "PaymentIntentId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentGatewayEvents_Provider_GatewayTransactionId",
                table: "PaymentGatewayEvents",
                columns: new[] { "Provider", "GatewayTransactionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentGatewayEvents_TenantId",
                table: "PaymentGatewayEvents",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentIntents_SpecialReference",
                table: "PaymentIntents",
                column: "SpecialReference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentIntents_Status",
                table: "PaymentIntents",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentIntents_StudentId",
                table: "PaymentIntents",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentIntents_StudentSubscriptionId",
                table: "PaymentIntents",
                column: "StudentSubscriptionId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentIntents_TenantId",
                table: "PaymentIntents",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymobAccounts_TenantId",
                table: "PaymobAccounts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymobAccounts_TenantId_Provider_Environment",
                table: "PaymobAccounts",
                columns: new[] { "TenantId", "Provider", "Environment" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymobAccounts_WebhookRouteToken",
                table: "PaymobAccounts",
                column: "WebhookRouteToken",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentTransactions_PaymentIntents_PaymentIntentId",
                table: "PaymentTransactions",
                column: "PaymentIntentId",
                principalTable: "PaymentIntents",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PaymentTransactions_PaymentIntents_PaymentIntentId",
                table: "PaymentTransactions");

            migrationBuilder.DropTable(
                name: "DataProtectionKeys");

            migrationBuilder.DropTable(
                name: "PaymentGatewayEvents");

            migrationBuilder.DropTable(
                name: "PaymobAccounts");

            migrationBuilder.DropTable(
                name: "PaymentIntents");

            migrationBuilder.DropIndex(
                name: "IX_StudentParents_TenantId",
                table: "StudentParents");

            migrationBuilder.DropIndex(
                name: "IX_PaymentTransactions_GatewayTransactionId",
                table: "PaymentTransactions");

            migrationBuilder.DropIndex(
                name: "IX_PaymentTransactions_PaymentIntentId",
                table: "PaymentTransactions");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "StudentParents");

            migrationBuilder.DropColumn(
                name: "GatewayTransactionId",
                table: "PaymentTransactions");

            migrationBuilder.DropColumn(
                name: "PaymentIntentId",
                table: "PaymentTransactions");
        }
    }
}
