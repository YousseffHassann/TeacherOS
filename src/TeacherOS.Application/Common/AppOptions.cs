namespace TeacherOS.Application.Common;

public sealed class AppOptions
{
    public const string SectionName = "App";

    /// <summary>Public URL of the SPA — used to build password-reset links.</summary>
    public string PublicWebUrl { get; set; } = "http://localhost:4200";

    /// <summary>Country calling code used to normalize local phone numbers (wa.me links).</summary>
    public string DefaultPhoneCountryCode { get; set; } = "20";
}

/// <summary>Builds wa.me "click to chat" links — WhatsApp without any API credentials.</summary>
public static class WhatsAppLink
{
    /// <summary>International digits (e.g. "201012345678"), or null when unusable.</summary>
    public static string? TryNormalize(string? phone, string countryCode)
    {
        var digits = new string((phone ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("00")) digits = digits[2..];                      // 0020… → 20…
        else if (digits.StartsWith('0')) digits = countryCode + digits.TrimStart('0'); // local → E.164
        return digits.Length < 10 ? null : digits;
    }

    /// <summary>Link with prefilled text, or null when the phone number is unusable.</summary>
    public static string? TryBuild(string? phone, string countryCode, string message) =>
        TryNormalize(phone, countryCode) is { } digits
            ? $"https://wa.me/{digits}?text={Uri.EscapeDataString(message)}"
            : null;
}
