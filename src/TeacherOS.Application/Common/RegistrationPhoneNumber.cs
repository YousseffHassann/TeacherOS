using System.Globalization;
using System.Text.RegularExpressions;

namespace TeacherOS.Application.Common;

/// <summary>
/// The phone rule for the public signup form: the number must be a reachable WhatsApp mobile,
/// because the signup's login details travel over WhatsApp. Returns international digits
/// ("201012345678") or null. Mirrored by <c>web/src/app/core/registration-phone.ts</c>.
/// </summary>
public static class RegistrationPhoneNumber
{
    /// <summary>Mobile national-number shapes for the countries the centers are in. Country
    /// codes are prefix-free, so "starts with the code" identifies the country exactly; any
    /// other country only gets the generic length check.</summary>
    private static readonly Dictionary<string, Regex> MobileNumbers = new()
    {
        ["20"] = new(@"^1[0125][0-9]{8}$"), // Egypt: 010 / 011 / 012 / 015 + 8 digits
        ["966"] = new(@"^5[0-9]{8}$"),      // Saudi Arabia: 05x xxx xxxx
    };

    public static string? TryNormalize(string? phone, string countryCode = "20")
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        // Invisible bidi marks (U+200E, U+2066…) wrap numbers copied from RTL text or contact
        // cards; Arabic-Indic digits come from Arabic keyboards. Neither makes a number invalid.
        var cleaned = new string(phone
            .Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.Format)
            .Select(WhatsAppLink.FoldDigit)
            .ToArray()).Trim();
        if (!Regex.IsMatch(cleaned, @"^\+?[0-9\s().\-]+$")) return null;

        var digits = new string(cleaned.Where(char.IsAsciiDigit).ToArray());
        if (!cleaned.StartsWith('+'))
        {
            if (digits.StartsWith("00")) digits = digits[2..];                  // 0020 101…
            else if (digits.StartsWith('0')) digits = countryCode + digits[1..]; // 0101… (national)
            else if (!digits.StartsWith(countryCode)) digits = countryCode + digits; // 101… (lost its 0)
        }

        var known = MobileNumbers.Keys.Append(countryCode)
            .FirstOrDefault(code => digits.StartsWith(code, StringComparison.Ordinal));
        if (known is not null && digits.Length > known.Length && digits[known.Length] == '0')
            digits = known + digits[(known.Length + 1)..]; // trunk zero kept after the code: +20 0101…

        if (!Regex.IsMatch(digits, @"^[1-9][0-9]{9,14}$")) return null; // E.164, WhatsApp's 10-digit floor
        return known is not null && MobileNumbers.TryGetValue(known, out var mobile)
            && !mobile.IsMatch(digits[known.Length..])
            ? null
            : digits;
    }
}
