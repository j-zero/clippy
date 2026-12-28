namespace Clippy.Core;

/// <summary>
/// Most recent first. Adding an existing entry moves it to the front; the oldest entries drop out.
/// Pinned entries stay until they are unpinned and do not count towards the capacity.
/// </summary>
public sealed class History<T>(int capacity, IEqualityComparer<T>? comparer = null)
{
    private int _capacity = capacity;
    private readonly List<T> _pinned = [];
    private readonly List<T> _recent = [];
    private readonly IEqualityComparer<T> _comparer = comparer ?? EqualityComparer<T>.Default;

    public IReadOnlyList<T> Pinned => _pinned;
    public IReadOnlyList<T> Recent => _recent;

    public void Add(T item)
    {
        if (Find(_pinned, item) >= 0) return;
        if (Find(_recent, item) is >= 0 and var existing) _recent.RemoveAt(existing);
        _recent.Insert(0, item);
        Trim();
    }

    /// <summary>Changes how many entries are kept. Returns true if entries had to go.</summary>
    public bool Resize(int newCapacity)
    {
        _capacity = newCapacity;
        return Trim();
    }

    private bool Trim()
    {
        if (_recent.Count <= _capacity) return false;
        _recent.RemoveRange(_capacity, _recent.Count - _capacity);
        return true;
    }

    /// <summary>Pins the entry, or puts it back to the front of the recent ones.</summary>
    public void TogglePin(T item)
    {
        if (Find(_pinned, item) is >= 0 and var pinned)
        {
            _pinned.RemoveAt(pinned);
            Add(item);
        }
        else
        {
            if (Find(_recent, item) is >= 0 and var recent) _recent.RemoveAt(recent);
            _pinned.Add(item);
        }
    }

    /// <summary>Adds saved entries behind those that already exist.</summary>
    public void Restore(IEnumerable<T> pinned, IEnumerable<T> recent)
    {
        foreach (var item in pinned)
        {
            if (Find(_pinned, item) >= 0) continue;
            if (Find(_recent, item) is >= 0 and var known) _recent.RemoveAt(known);
            _pinned.Add(item);
        }
        foreach (var item in recent)
            if (_recent.Count < _capacity && Find(_pinned, item) < 0 && Find(_recent, item) < 0) _recent.Add(item);
    }

    /// <summary>Forgets everything that is not pinned.</summary>
    public void ClearRecent() => _recent.Clear();

    private int Find(List<T> list, T item) => list.FindIndex(x => _comparer.Equals(x, item));
}
