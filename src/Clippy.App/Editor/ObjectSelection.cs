using Clippy.Core.Editing;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.App.Editor;

/// <summary>The select tool: picks an object, moves it or drags one of its handles.</summary>
public sealed class ObjectSelection(EditorDocument document)
{
    private const float HandleSize = 5; // half the edge length in screen pixels
    private Grab? _grab;

    private sealed record Grab(EditorObject Original, int? Handle, SKPoint From, EditorObject Result);

    public int? Index { get; private set; }
    public EditorObject? Selected => Index is { } i ? _grab?.Result ?? document.Objects[i] : null;

    /// <summary>The objects including an unfinished movement, null if nothing is being moved.</summary>
    public IReadOnlyList<EditorObject>? Moving
    {
        get
        {
            if (_grab == null || Index is not { } index) return null;
            var objects = document.Objects.ToList();
            objects[index] = _grab.Result;
            return objects;
        }
    }

    public void Select(int? index)
    {
        _grab = null;
        Index = index;
    }

    /// <summary>To be called when the document changed; undo may have removed the object.</summary>
    public void Validate()
    {
        _grab = null;
        if (Index >= document.Objects.Count) Index = null;
    }

    public void Press(SKPoint p, double zoom)
    {
        var tolerance = (float)(HandleSize / zoom);
        if (Selected is { } selected)
            for (var i = 0; i < selected.Handles.Count; i++)
                if (SKPoint.Distance(selected.Handles[i], p) <= tolerance * 2)
                {
                    _grab = new Grab(selected, i, p, selected);
                    return;
                }
        _grab = null;
        Index = null;
        for (var i = document.Objects.Count - 1; i >= 0; i--) // topmost first
            if (document.Objects[i].IsHit(p, tolerance))
            {
                Index = i;
                _grab = new Grab(document.Objects[i], null, p, document.Objects[i]);
                return;
            }
    }

    public void Move(SKPoint p)
    {
        if (_grab is { } g) _grab = g with { Result = g.Handle is { } handle ? g.Original.WithHandle(handle, p) : g.Original.MovedBy(p - g.From) };
    }

    /// <summary>Returns true if the document was changed.</summary>
    public bool Release()
    {
        if (_grab is not { } g || Index is not { } index) return false;
        _grab = null;
        if (g.Result.Equals(g.Original) || g.Handle == null && g.Result.Bounds == g.Original.Bounds) return false;
        document.Replace(index, g.Result);
        return true;
    }

    public void Cancel() => _grab = null;

    public void Draw(SKCanvas c, double zoom)
    {
        if (Selected is not { } selected) return;
        var px = (float)(1 / zoom);
        Drawing.DashedFrame(c, SKRect.Inflate(selected.Bounds, 4 * px, 4 * px), px);
        using var fill = new SKPaint { Color = SKColors.White };
        using var pen = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = px, Color = SKColors.Black };
        foreach (var handle in selected.Handles)
        {
            var box = SKRect.Create(handle.X - HandleSize * px, handle.Y - HandleSize * px, 2 * HandleSize * px, 2 * HandleSize * px);
            c.DrawRect(box, fill);
            c.DrawRect(box, pen);
        }
    }
}
