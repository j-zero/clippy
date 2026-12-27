using Tmds.DBus.Protocol;

namespace Clippy.App.Platform.Linux;

/// <summary>Request/response handling shared by all xdg-desktop-portal interfaces.</summary>
internal sealed class Portal(DBusConnection bus)
{
    public const string Service = "org.freedesktop.portal.Desktop", ObjectPath = "/org/freedesktop/portal/desktop";
    private int _counter;

    public delegate void WriteArguments(ref MessageWriter writer, Dictionary<string, VariantValue> options);

    public async Task<Dictionary<string, VariantValue>> RequestAsync(string iface, string member, string signature,
        WriteArguments write, Dictionary<string, VariantValue>? options = null)
    {
        var token = $"clippy{Environment.ProcessId}_{++_counter}";
        options = new(options ?? []) { ["handle_token"] = token };
        var request = $"{ObjectPath}/request/{bus.UniqueName!.TrimStart(':').Replace('.', '_')}/{token}";
        var done = new TaskCompletionSource<(uint Code, Dictionary<string, VariantValue> Results)>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Subscribe first: the answer may arrive before the call returns.
        using var subscription = await bus.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Interface = "org.freedesktop.portal.Request", Member = "Response", Path = request },
            static (Message m, object? _) => { var r = m.GetBodyReader(); return (r.ReadUInt32(), r.ReadDictionaryOfStringToVariantValue()); },
            (Notification<(uint, Dictionary<string, VariantValue>)> n) =>
            {
                if (n.HasValue) done.TrySetResult(n.Value);
                else done.TrySetException(n.Exception ?? new IOException("D-Bus-Verbindung beendet"));
            }, emitOnCapturedContext: false, ObserverFlags.None);
        await CallAsync(iface, member, signature, (ref MessageWriter w) => write(ref w, options));
        var (code, results) = await done.Task;
        return code switch
        {
            0 => results,
            1 => throw new OperationCanceledException($"{member} wurde abgelehnt."),
            _ => throw new IOException($"Das Desktop-Portal hat {member} nicht ausgeführt."),
        };
    }

    public delegate void WriteBody(ref MessageWriter writer);

    public Task CallAsync(string iface, string member, string signature, WriteBody write, string service = Service, string path = ObjectPath)
    {
        var writer = bus.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(service, path, iface, member, signature.Length == 0 ? null : signature, MessageFlags.None);
            write(ref writer);
            return bus.CallMethodAsync(writer.CreateMessage());
        }
        finally { writer.Dispose(); }
    }

    public async Task<string> CreateSessionAsync(string iface)
    {
        var result = await RequestAsync(iface, "CreateSession", "a{sv}", static (ref w, o) => w.WriteDictionary(o),
            new() { ["session_handle_token"] = $"clippy{Environment.ProcessId}_{++_counter}" });
        return result["session_handle"].GetString();
    }
}
