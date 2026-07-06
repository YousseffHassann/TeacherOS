using QRCoder;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Infrastructure.QrCodes;

/// <summary>QRCoder-based PNG renderer; PngByteQRCode is fully managed (no GDI+), so it runs anywhere.</summary>
public sealed class QrCoderImageGenerator : IQrCodeImageGenerator
{
    public byte[] GeneratePng(string payload, int pixelsPerModule = 10)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.Q);
        using var png = new PngByteQRCode(data);
        return png.GetGraphic(pixelsPerModule);
    }
}
