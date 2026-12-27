using System.Diagnostics;
using System.Text;
using Clippy.Core.Imaging;
using Clippy.Core.Recognition;
using SkiaSharp;

namespace Clippy.App;

public interface ITextRecognizer
{
    Task<RecognizedText> RecognizeAsync(SKBitmap image);
}

/// <summary>Text recognition with the locally installed Tesseract program. Images never leave the computer.</summary>
/// <param name="languages">For example "deu+eng", which is also the default. Languages we do not ship must be installed.</param>
public sealed class Tesseract(Func<string?> languages) : ITextRecognizer
{
    /// <summary>The Windows setup brings the program along, on Linux it comes from the package manager.</summary>
    private static readonly string Program = Path.Combine(AppContext.BaseDirectory, "tesseract", "tesseract.exe") is var own && File.Exists(own) ? own : "tesseract";
    private static readonly string Shipped = Path.Combine(AppContext.BaseDirectory, "tessdata");

    public async Task<RecognizedText> RecognizeAsync(SKBitmap image)
    {
        var language = languages() is { Length: > 0 } configured ? configured : "deu+eng";
        // Tesseract is trained on 300 dpi scans; screen text is recognized far better when enlarged.
        var scale = Math.Clamp(6000.0 / Math.Max(image.Width, image.Height), 1, 3);
        // Encoded before the first await: the caller may dispose the image afterwards.
        byte[] png;
        using (var large = ImageOps.Resize(image, (int)(image.Width * scale), (int)(image.Height * scale), ResizeMode.Bicubic))
            png = ImageFile.Encode(large, ".png");
        string[] data = language.Split('+').All(l => File.Exists(Path.Combine(Shipped, l + ".traineddata"))) ? ["--tessdata-dir", Shipped] : [];
        var tsv = await RunAsync(png, ["stdin", "stdout", .. data, "-l", language, "--dpi", "300", "--psm", "3", "-c", "tessedit_create_tsv=1"]);
        return RecognizedText.FromTsv(tsv, scale);
    }

    private static async Task<string> RunAsync(byte[] input, string[] args)
    {
        Process process;
        try
        {
            process = Process.Start(new ProcessStartInfo(Program, args)
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true,
            })!;
        }
        catch (System.ComponentModel.Win32Exception e) { throw new IOException("Für die Texterkennung wird das Programm tesseract benötigt. Bitte das gleichnamige Paket installieren.", e); }
        using (process)
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            try { await process.StandardInput.BaseStream.WriteAsync(input); }
            catch (IOException) { } // it quit early; the exit code and message below say why
            process.StandardInput.Close();
            await process.WaitForExitAsync();
            return process.ExitCode == 0 ? await output : throw new IOException("Texterkennung fehlgeschlagen: " + (await error).Trim());
        }
    }
}
