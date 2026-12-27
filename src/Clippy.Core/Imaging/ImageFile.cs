using System.Buffers.Binary;
using SkiaSharp;

namespace Clippy.Core.Imaging;

public static class ImageFile
{
    public static readonly IReadOnlyList<string> ReadableExtensions = [".png", ".jpg", ".jpeg", ".jpe", ".bmp", ".gif", ".webp", ".ico"];
    public static readonly IReadOnlyList<string> WritableExtensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".tif", ".tiff"];

    public static bool IsReadable(string path) =>
        ReadableExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Decodes an image and applies the EXIF orientation. Null if it is not a supported image.</summary>
    public static SKBitmap? Decode(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec == null) return null;
        using var raw = SKBitmap.Decode(codec);
        if (raw == null) return null;
        switch (codec.EncodedOrigin)
        {
            case SKEncodedOrigin.RightTop: return ImageOps.Apply(raw, Transform.Rotate90);
            case SKEncodedOrigin.LeftBottom: return ImageOps.Apply(raw, Transform.Rotate270);
            case SKEncodedOrigin.TopRight: return ImageOps.Apply(raw, Transform.FlipHorizontal);
            case SKEncodedOrigin.BottomLeft: return ImageOps.Apply(raw, Transform.FlipVertical);
            case SKEncodedOrigin.BottomRight:
                using (var half = ImageOps.Apply(raw, Transform.Rotate90)) return ImageOps.Apply(half, Transform.Rotate90);
            default: return ImageOps.Copy(raw);
        }
    }

    public static SKBitmap Load(string path) =>
        Decode(File.ReadAllBytes(path)) ?? throw new InvalidDataException("Kein unterstütztes Bildformat.");

    public static void Save(SKBitmap bitmap, string path)
    {
        var bytes = Encode(bitmap, Path.GetExtension(path));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, bytes);
    }

    public static byte[] Encode(SKBitmap bitmap, string extension)
    {
        switch (extension.ToLowerInvariant())
        {
            case ".png": return Skia(bitmap, SKEncodedImageFormat.Png, 100);
            case ".webp": return Skia(bitmap, SKEncodedImageFormat.Webp, 95);
            case ".jpg" or ".jpeg" or ".jpe":
                using (var flat = Flatten(bitmap)) return Skia(flat, SKEncodedImageFormat.Jpeg, 92);
            case ".bmp":
                using (var flat = Flatten(bitmap)) return Bmp(flat);
            case ".tif" or ".tiff":
                using (var flat = Flatten(bitmap)) return Tiff(flat);
            default: throw new NotSupportedException($"Das Format \"{extension}\" kann nicht gespeichert werden.");
        }
    }

    // Formats without transparency would otherwise turn transparent areas black.
    private static SKBitmap Flatten(SKBitmap bitmap) =>
        ImageOps.Paint(bitmap, c => c.DrawColor(SKColors.White, SKBlendMode.DstOver));

    private static byte[] Skia(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
    {
        using var data = bitmap.Encode(format, quality) ?? throw new InvalidOperationException("Bild konnte nicht kodiert werden.");
        return data.ToArray();
    }

    private static byte[] Bmp(SKBitmap bitmap)
    {
        int w = bitmap.Width, h = bitmap.Height, stride = (w * 3 + 3) & ~3;
        var file = new byte[54 + stride * h];
        var s = file.AsSpan();
        s[0] = (byte)'B'; s[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(s[2..], file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(s[10..], 54);
        BinaryPrimitives.WriteInt32LittleEndian(s[14..], 40);
        BinaryPrimitives.WriteInt32LittleEndian(s[18..], w);
        BinaryPrimitives.WriteInt32LittleEndian(s[22..], h);
        BinaryPrimitives.WriteInt16LittleEndian(s[26..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(s[28..], 24);
        BinaryPrimitives.WriteInt32LittleEndian(s[34..], stride * h);
        var pixels = bitmap.GetPixelSpan();
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                pixels.Slice((y * w + x) * 4, 3).CopyTo(s[(54 + (h - 1 - y) * stride + x * 3)..]);
        return file;
    }

    private const int BmpFileHeader = 14;

    /// <summary>A Windows clipboard bitmap (CF_DIB), which is a BMP file without its file header.</summary>
    public static byte[] EncodeDib(SKBitmap bitmap) => Encode(bitmap, ".bmp")[BmpFileHeader..];

    public static SKBitmap? DecodeDib(byte[] dib)
    {
        if (dib.Length < 40) return null;
        var s = dib.AsSpan();
        int header = BinaryPrimitives.ReadInt32LittleEndian(s), bits = BinaryPrimitives.ReadInt16LittleEndian(s[14..]);
        int compression = BinaryPrimitives.ReadInt32LittleEndian(s[16..]), colors = BinaryPrimitives.ReadInt32LittleEndian(s[32..]);
        var masks = header == 40 ? compression switch { 3 => 12, 6 => 16, _ => 0 } : 0; // newer headers contain the masks
        if (colors == 0 && bits <= 8) colors = 1 << bits;
        var file = new byte[BmpFileHeader + dib.Length];
        file[0] = (byte)'B'; file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), BmpFileHeader + header + masks + colors * 4);
        dib.CopyTo(file, BmpFileHeader);
        return Decode(file);
    }

    /// <summary>Uncompressed baseline RGB TIFF with a single strip.</summary>
    private static byte[] Tiff(SKBitmap bitmap)
    {
        int w = bitmap.Width, h = bitmap.Height, size = w * h * 3;
        (short Tag, short Type, int Count, int Value)[] tags =
        [
            (256, 4, 1, w), (257, 4, 1, h), (258, 3, 3, 0), (259, 3, 1, 1), (262, 3, 1, 2),
            (273, 4, 1, 0), (277, 3, 1, 3), (278, 4, 1, h), (279, 4, 1, size),
        ];
        var bitsAt = 8 + 2 + tags.Length * 12 + 4;
        var pixelsAt = bitsAt + 6;
        var file = new byte[pixelsAt + size];
        var s = file.AsSpan();
        s[0] = s[1] = (byte)'I';
        BinaryPrimitives.WriteInt16LittleEndian(s[2..], 42);
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], 8);
        BinaryPrimitives.WriteInt16LittleEndian(s[8..], (short)tags.Length);
        for (var i = 0; i < tags.Length; i++)
        {
            var entry = s[(10 + i * 12)..];
            BinaryPrimitives.WriteInt16LittleEndian(entry, tags[i].Tag);
            BinaryPrimitives.WriteInt16LittleEndian(entry[2..], tags[i].Type);
            BinaryPrimitives.WriteInt32LittleEndian(entry[4..], tags[i].Count);
            BinaryPrimitives.WriteInt32LittleEndian(entry[8..], tags[i].Tag switch { 258 => bitsAt, 273 => pixelsAt, _ => tags[i].Value });
        }
        for (var i = 0; i < 3; i++) BinaryPrimitives.WriteInt16LittleEndian(s[(bitsAt + i * 2)..], 8);
        var pixels = bitmap.GetPixelSpan();
        for (var i = 0; i < w * h; i++)
        {
            s[pixelsAt + i * 3] = pixels[i * 4 + 2];
            s[pixelsAt + i * 3 + 1] = pixels[i * 4 + 1];
            s[pixelsAt + i * 3 + 2] = pixels[i * 4];
        }
        return file;
    }
}
