namespace Clippy.App;

/// <summary>In-memory log for the debug window. Never write clipboard contents here.</summary>
public static class Log
{
    private const int Capacity = 500;
    private static readonly Queue<string> Lines = [];

    public static event Action<string>? Added;

    public static void Write(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss} {message}";
        lock (Lines)
        {
            Lines.Enqueue(line);
            if (Lines.Count > Capacity) Lines.Dequeue();
        }
        Console.Error.WriteLine(line);
        Added?.Invoke(line);
    }

    public static string All() { lock (Lines) return string.Join('\n', Lines); }

    /// <summary>For tasks nobody awaits: errors end up in the log instead of vanishing.</summary>
    public static async void Observe(Task task, string what)
    {
        try { await task; }
        catch (OperationCanceledException) { }
        catch (Exception e) { Write($"{what}: {e.Message}"); }
    }
}
