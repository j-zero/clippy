using System.Collections.Immutable;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.Core.Editing;

/// <summary>
/// The image being edited: a bitmap with editable objects on top, plus undo and redo. An undo step is created exactly
/// when something changes, so clicks without effect never cost an extra undo.
/// </summary>
public sealed class EditorDocument(long maxHistoryBytes = 512L * 1024 * 1024) : IDisposable
{
    private sealed record State(SKBitmap Base, ImmutableList<EditorObject> Objects);

    private readonly LinkedList<State> _undo = [];
    private readonly Stack<State> _redo = [];
    private State? _state;
    private object? _mergeKey;

    /// <summary>The image as everyone else sees it, with all objects drawn into it.</summary>
    public SKBitmap? Current { get; private set; }
    /// <summary>The image without the objects.</summary>
    public SKBitmap? Base => _state?.Base;
    public IReadOnlyList<EditorObject> Objects => _state?.Objects ?? [];
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Raised after every change. The previous bitmaps may be disposed from here on.</summary>
    public event Action? Changed;

    /// <summary>Replaces the image and drops all objects. The document takes ownership of the bitmap.</summary>
    public void Set(SKBitmap bitmap)
    {
        if (ReferenceEquals(bitmap, Current) || ReferenceEquals(bitmap, Base))
            throw new ArgumentException("Operationen müssen ein neues Bild liefern.", nameof(bitmap));
        Push(new State(bitmap, []));
    }

    /// <summary>Replaces the image including its objects, e.g. from a file.</summary>
    public void Set(SKBitmap bitmap, IEnumerable<EditorObject> objects) => Push(new State(bitmap, [.. objects]));

    /// <summary>
    /// Changes pixels. Objects become part of the image first: a redaction must really remove them,
    /// not leave them movable on top of it.
    /// </summary>
    public void Apply(Func<SKBitmap, SKBitmap> operation)
    {
        if (Current != null) Set(operation(Current));
    }

    /// <summary>Crops the image; objects stay editable.</summary>
    public void Crop(SKRectI area)
    {
        if (_state == null) return;
        var offset = new SKPoint(-area.Left, -area.Top);
        Push(new State(ImageOps.Crop(_state.Base, area), _state.Objects.ConvertAll(o => o.MovedBy(offset))));
    }

    public void Add(EditorObject o) => Update(list => list.Add(o));
    public void RemoveAt(int index) => Update(list => list.RemoveAt(index));

    /// <param name="mergeKey">Successive changes with an equal key, such as moving in small steps, form one undo step.</param>
    public void Replace(int index, EditorObject o, object? mergeKey = null)
    {
        if (!Objects[index].Equals(o)) Update(list => list.SetItem(index, o), mergeKey);
    }

    private void Update(Func<ImmutableList<EditorObject>, ImmutableList<EditorObject>> change, object? mergeKey = null)
    {
        if (_state != null) Push(_state with { Objects = change(_state.Objects) }, mergeKey);
    }

    public bool Undo()
    {
        if (_state == null || _undo.Last is not { } last) return false;
        _undo.RemoveLast();
        _redo.Push(_state);
        Activate(last.Value);
        return true;
    }

    public bool Redo()
    {
        if (_state == null || !_redo.TryPop(out var next)) return false;
        _undo.AddLast(_state);
        Activate(next);
        return true;
    }

    public void Clear()
    {
        var old = _undo.Concat(_redo).ToList();
        _undo.Clear();
        _redo.Clear();
        Activate(null, old);
    }

    public void Dispose() => Clear();

    private void Push(State next, object? mergeKey = null)
    {
        var dropped = _redo.ToList();
        _redo.Clear();
        if (_state != null && (mergeKey == null || !mergeKey.Equals(_mergeKey))) _undo.AddLast(_state);
        while (_undo.Count > 1 && _undo.Select(s => s.Base).Distinct().Sum(b => (long)b.ByteCount) > maxHistoryBytes)
        {
            dropped.Add(_undo.First!.Value);
            _undo.RemoveFirst();
        }
        Activate(next, dropped, mergeKey);
    }

    private void Activate(State? next, IEnumerable<State>? dropped = null, object? mergeKey = null)
    {
        var unused = (dropped ?? []).Select(s => s.Base).ToHashSet();
        if (Current != null) unused.Add(Current);
        if (_state != null) unused.Add(_state.Base);
        _state = next;
        _mergeKey = mergeKey;
        Current = next == null || next.Objects.IsEmpty ? next?.Base
            : ImageOps.Paint(next.Base, c => ObjectRenderer.Draw(c, next.Objects, next.Base.Width, next.Base.Height));
        Changed?.Invoke();
        // States share bitmaps, so only those that no state needs any more may go.
        unused.ExceptWith(_undo.Concat(_redo).Select(s => s.Base));
        if (_state != null) unused.Remove(_state.Base);
        foreach (var bitmap in unused) bitmap.Dispose();
    }
}
