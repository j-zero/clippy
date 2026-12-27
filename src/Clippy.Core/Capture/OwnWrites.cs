using System.Security.Cryptography;

namespace Clippy.Core.Capture;

/// <summary>
/// Recognizes content we wrote ourselves on systems that do not name the clipboard owner. As soon as something else
/// was copied, our last content is forgotten: copying the same text again later is a new, foreign change.
/// </summary>
public sealed class OwnWrites
{
    private readonly Lock _lock = new();
    private byte[]? _hash;
    private int _version;

    /// <summary>To be fetched before reading, so a write that happens meanwhile is not forgotten.</summary>
    public int Version { get { lock (_lock) return _version; } }

    /// <summary>To be called right before and right after writing.</summary>
    public void Written(ReadOnlySpan<byte> content)
    {
        lock (_lock) (_hash, _version) = (SHA256.HashData(content), _version + 1);
    }

    public bool IsOwn(ReadOnlySpan<byte> content, int versionBeforeReading)
    {
        lock (_lock)
        {
            if (_hash == null) return false;
            if (content.Length > 0 && SHA256.HashData(content).AsSpan().SequenceEqual(_hash)) return true;
            if (_version == versionBeforeReading) _hash = null;
            return false;
        }
    }
}
