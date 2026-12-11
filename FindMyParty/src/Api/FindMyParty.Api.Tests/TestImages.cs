using SkiaSharp;

namespace FindMyParty.Api.Tests;

/// <summary>Real pictures for upload tests: the API decodes every upload, so a few magic bytes no longer pass.</summary>
public static class TestImages
{
    public static byte[] Png(int width = 2, int height = 2) => Encode(width, height, SKEncodedImageFormat.Png);
    public static byte[] Jpeg(int width = 2, int height = 2) => Encode(width, height, SKEncodedImageFormat.Jpeg);

    private static byte[] Encode(int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(new SKColor(0xEC, 0x5B, 0x93));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    /// <summary>A JPEG with an EXIF block carrying a GPS position (made by hand: an APP1 segment after SOI).</summary>
    public static byte[] JpegWithExif(int width = 4, int height = 4)
    {
        var jpeg = Jpeg(width, height);
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0, 0x2A, 0, 0, 0, 8, // TIFF header, big endian, IFD at 8
            0, 1, // one entry
            0x88, 0x25, 0, 4, 0, 0, 0, 1, 0, 0, 0, 0, // GPSInfo pointer (tag 0x8825)
            0, 0, 0, 0, // no next IFD
            (byte)'G', (byte)'P', (byte)'S', 0,
        ];
        return [.. jpeg[..2], .. exif, .. jpeg[2..]];
    }
}
