using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Clippy.Core;

/// <summary>Runs a program and collects its output. Input goes through a pipe, so it is not visible in the process list.</summary>
public static class ExternalProgram
{
    public sealed record Result(int ExitCode, string Output, string Error);

    /// <exception cref="IOException">The program is missing or takes longer than allowed.</exception>
    public static async Task<Result> RunAsync(string program, IEnumerable<string> arguments, string? input = null, TimeSpan? timeout = null)
    {
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo(program, arguments)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
        };
        Process process;
        try { process = Process.Start(start)!; }
        catch (Win32Exception e) { throw new IOException($"„{program}“ konnte nicht gestartet werden: {e.Message}", e); }
        using (process)
        {
            using var limit = timeout is { } t ? new CancellationTokenSource(t) : new CancellationTokenSource();
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(limit.Token);
                var error = process.StandardError.ReadToEndAsync(limit.Token);
                try
                {
                    if (input != null) await process.StandardInput.WriteAsync(input.AsMemory(), limit.Token);
                    process.StandardInput.Close();
                }
                catch (IOException) { } // it does not have to read its input
                await process.WaitForExitAsync(limit.Token);
                return new Result(process.ExitCode, await output, await error);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new IOException($"„{program}“ hat zu lange gebraucht und wurde beendet.");
            }
        }
    }
}
