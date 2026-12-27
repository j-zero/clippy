using System.Text;
using SkiaSharp;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

namespace Clippy.Core.Imaging;

public static class QrCode
{
    private const int ModuleSize = 8, QuietZone = 4;

    /// <exception cref="InvalidDataException">The text is too long.</exception>
    public static SKBitmap Create(string text)
    {
        BitMatrix code;
        try
        {
            code = new QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 0, 0, new Dictionary<EncodeHintType, object>
            {
                [EncodeHintType.CHARACTER_SET] = "UTF-8", [EncodeHintType.MARGIN] = QuietZone,
                [EncodeHintType.ERROR_CORRECTION] = Encoding.UTF8.GetByteCount(text) > 1000 ? ErrorCorrectionLevel.L : ErrorCorrectionLevel.M,
            });
        }
        catch (WriterException e) { throw new InvalidDataException("Der Text ist zu lang für einen QR-Code.", e); }
        var bitmap = ImageOps.New(code.Width * ModuleSize, code.Height * ModuleSize);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var black = new SKPaint { Color = SKColors.Black };
        for (var y = 0; y < code.Height; y++)
            for (var x = 0; x < code.Width; x++)
                if (code[x, y]) canvas.DrawRect(x * ModuleSize, y * ModuleSize, ModuleSize, ModuleSize, black);
        return bitmap;
    }

    /// <summary>Reads all QR codes in the image, from top to bottom.</summary>
    public static IReadOnlyList<string> Read(SKBitmap image)
    {
        // On white, because transparent pixels would otherwise count as black.
        using var flat = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(image, 0, 0);
        }
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = { PossibleFormats = [BarcodeFormat.QR_CODE], TryHarder = true, TryInverted = true },
        };
        var source = new RGBLuminanceSource(flat.GetPixelSpan().ToArray(), flat.Width, flat.Height, RGBLuminanceSource.BitmapFormat.BGRA32);
        var found = reader.DecodeMultiple(source) ?? (reader.Decode(source) is { } one ? [one] : []);
        return [.. found.OrderBy(r => r.ResultPoints.Min(p => p.Y)).Select(r => r.Text).Distinct()];
    }
}
