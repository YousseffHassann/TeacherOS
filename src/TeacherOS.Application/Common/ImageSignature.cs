namespace TeacherOS.Application.Common;

/// <summary>
/// Magic-byte check for uploaded raster images. The extension picks the trusted content type;
/// this confirms the bytes actually are that format, so a renamed file can never be stored and
/// later embedded (as a data: URL) under an image content type it does not have.
/// </summary>
public static class ImageSignature
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Riff = [0x52, 0x49, 0x46, 0x46]; // "RIFF"
    private static readonly byte[] Webp = [0x57, 0x45, 0x42, 0x50]; // "WEBP"

    public static bool Matches(ReadOnlySpan<byte> bytes, string contentType) => contentType switch
    {
        "image/png" => bytes.Length >= Png.Length && bytes[..Png.Length].SequenceEqual(Png),
        "image/jpeg" => bytes.Length >= Jpeg.Length && bytes[..Jpeg.Length].SequenceEqual(Jpeg),
        "image/webp" => bytes.Length >= 12
                        && bytes[..4].SequenceEqual(Riff)
                        && bytes[8..12].SequenceEqual(Webp),
        _ => false,
    };
}
