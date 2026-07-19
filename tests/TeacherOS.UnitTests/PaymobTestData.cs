using System.Text.Json;
using TeacherOS.Infrastructure.Payments;

namespace TeacherOS.UnitTests;

/// <summary>
/// Builds Paymob processed-callback JSON + its HMAC for tests. The canonical string is written out
/// INDEPENDENTLY here, so if production's 20-field order in <see cref="PaymobCallback"/> ever drifts,
/// the signatures stop matching and the tests fail — a guard against silent field-order regressions.
/// </summary>
internal static class PaymobTestData
{
    public const string HmacSecret = "test-hmac-secret-0123456789ABCDEF";

    public sealed record Fields(
        long Id,
        long OrderId,
        string MerchantOrderId,
        long AmountCents = 5000,
        string Currency = "EGP",
        int IntegrationId = 100200,
        bool Success = true,
        bool Pending = false,
        bool ErrorOccured = false,
        bool HasParentTransaction = false,
        bool Is3ds = true,
        bool IsAuth = false,
        bool IsCapture = false,
        bool IsRefunded = false,
        bool IsStandalone = true,
        bool IsVoided = false,
        long Owner = 42,
        string CreatedAt = "2026-07-19T10:00:00",
        string? Pan = "1234",
        string SubType = "card",
        string Type = "card");

    // Order MUST match PaymobCallback.SignedFieldPath.
    public static string Canonical(Fields f) => string.Concat(
        f.AmountCents.ToString(), f.CreatedAt, f.Currency, B(f.ErrorOccured), B(f.HasParentTransaction),
        f.Id.ToString(), f.IntegrationId.ToString(), B(f.Is3ds), B(f.IsAuth), B(f.IsCapture), B(f.IsRefunded),
        B(f.IsStandalone), B(f.IsVoided), f.OrderId.ToString(), f.Owner.ToString(), B(f.Pending),
        f.Pan ?? "", f.SubType, f.Type, B(f.Success));

    public static string Json(Fields f) => JsonSerializer.Serialize(new
    {
        type = "TRANSACTION",
        obj = new
        {
            id = f.Id,
            amount_cents = f.AmountCents,
            created_at = f.CreatedAt,
            currency = f.Currency,
            error_occured = f.ErrorOccured,
            has_parent_transaction = f.HasParentTransaction,
            integration_id = f.IntegrationId,
            is_3d_secure = f.Is3ds,
            is_auth = f.IsAuth,
            is_capture = f.IsCapture,
            is_refunded = f.IsRefunded,
            is_standalone_payment = f.IsStandalone,
            is_voided = f.IsVoided,
            owner = f.Owner,
            pending = f.Pending,
            success = f.Success,
            order = new { id = f.OrderId, merchant_order_id = f.MerchantOrderId },
            source_data = new { pan = f.Pan, sub_type = f.SubType, type = f.Type }
        }
    });

    public static string Hmac(Fields f) => PaymobHmac.ComputeHex(Canonical(f), HmacSecret);

    private static string B(bool value) => value ? "true" : "false";
}
