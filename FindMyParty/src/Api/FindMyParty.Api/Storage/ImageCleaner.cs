using FindMyParty.Api.Common;
using SkiaSharp;

namespace FindMyParty.Api.Storage;

/// <summary>
/// Every uploaded picture is decoded and drawn again before it is stored: what was hidden in the file (EXIF with GPS
/// position, camera, comments) is gone, a phone photo's rotation is applied to the pixels, and anything larger than
/// <see cref="MaxSide"/> pixels on its long side is scaled down. A file that does not decode is refused.
/// </summary>
public static class ImageCleaner
{
    public const int MaxSide = 4096;
    /// <summary>Pixels decoded at most (about 96 MB of memory), so a small file cannot claim a gigantic picture.</summary>
    public const long MaxDecodedPixels = 24_000_000;
    /// <summary>Pictures cleaned at the same time; each can hold a few hundred MB for a moment.</summary>
    private static readonly SemaphoreSlim Cleaning = new(2);
    public const int Quality = 85;

    public static ApiException Unreadable() => ApiException.Invalid("Only JPEG, PNG and WebP images are allowed.", "image_invalid");

    /// <summary>The picture, re-encoded in the same format, and its type. Throws 400 image_invalid or image_too_large.</summary>
    public static (MemoryStream Content, ImageKind Kind) Clean(Stream input, ImageKind kind)
    {
        using var data = SKData.Create(input) ?? throw Unreadable();
        using var codec = SKCodec.Create(data) ?? throw Unreadable();
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0) throw Unreadable();

        // JPEG decodes straight at 1/2, 1/4 or 1/8 size: a huge photo never has to fit in memory whole.
        var scale = Math.Min(1f, MaxSide / (float)Math.Max(info.Width, info.Height));
        var size = scale < 1f ? codec.GetScaledDimensions(scale) : new SKSizeI(info.Width, info.Height);
        if ((long)size.Width * size.Height > MaxDecodedPixels)
            throw ApiException.Invalid($"That picture is too large. Up to {MaxSide} pixels on the long side works best.", "image_too_large");

        using var decoded = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var result = codec.GetPixels(decoded.Info, decoded.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) throw Unreadable();

        // Each step makes a new bitmap only when it changes something.
        using var oriented = Orient(decoded, codec.EncodedOrigin);
        var upright = oriented ?? decoded;
        upright.SetImmutable();
        using var fittedCopy = Fit(upright);
        var fitted = fittedCopy ?? upright;
        fitted.SetImmutable();

        var format = kind.ContentType switch
        {
            "image/png" => SKEncodedImageFormat.Png,
            "image/webp" => SKEncodedImageFormat.Webp,
            _ => SKEncodedImageFormat.Jpeg,
        };
        using var image = SKImage.FromBitmap(fitted);
        using var encoded = image.Encode(format, Quality) ?? throw Unreadable();
        var output = new MemoryStream();
        encoded.SaveTo(output);
        output.Position = 0;
        return (output, kind);
    }

    /// <summary>Scales down to MaxSide on the long side; null when it already fits.</summary>
    private static SKBitmap? Fit(SKBitmap source)
    {
        var longest = Math.Max(source.Width, source.Height);
        if (longest <= MaxSide) return null;
        var factor = MaxSide / (double)longest;
        var width = Math.Max(1, (int)Math.Round(source.Width * factor));
        var height = Math.Max(1, (int)Math.Round(source.Height * factor));
        var target = new SKBitmap(new SKImageInfo(width, height, source.ColorType, source.AlphaType));
        using var canvas = new SKCanvas(target);
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return target;
    }

    /// <summary>Turns the pixels the way the camera's EXIF orientation says, since the EXIF itself is not kept. Null when upright.</summary>
    private static SKBitmap? Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft) return null;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var width = swap ? source.Height : source.Width;
        var height = swap ? source.Width : source.Height;
        var target = new SKBitmap(new SKImageInfo(width, height, source.ColorType, source.AlphaType));
        using var canvas = new SKCanvas(target);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Translate(width, 0); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomRight: canvas.Translate(width, height); canvas.RotateDegrees(180); break;
            case SKEncodedOrigin.BottomLeft: canvas.Translate(0, height); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.LeftTop: canvas.Scale(-1, 1); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(width, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(width, height); canvas.Scale(1, -1); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, height); canvas.RotateDegrees(270); break;
        }
        canvas.DrawBitmap(source, 0, 0);
        return target;
    }

    /// <summary>
    /// The upload as it will be stored: 400 when there is no file or it is not a JPEG, PNG or WebP that decodes.
    /// Shared by every upload endpoint.
    /// </summary>
    public static async Task<(MemoryStream Content, ImageKind Kind)> ReadAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) throw ApiException.Invalid("Choose a picture to upload.", "image_missing");
        await using var stream = file.OpenReadStream();
        // The type comes from the bytes, not from the file name or what the client claims.
        var kind = await ImageSniffer.DetectAsync(stream, ct) ?? throw Unreadable();
        await Cleaning.WaitAsync(ct);
        try
        {
            return Clean(stream, kind);
        }
        finally
        {
            Cleaning.Release();
        }
    }
}
