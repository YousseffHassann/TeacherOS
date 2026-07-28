using System.Text;

namespace TeacherOS.Infrastructure.Security;

/// <summary>URL-safe base64 (no padding), used by the HMAC stream-token format.</summary>
public static class Base64Url
{
    public static string Encode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Decode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '='));
    }

    public static string EncodeString(string value) => Encode(Encoding.UTF8.GetBytes(value));
}
