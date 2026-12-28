using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Clippy.Core.Editing;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.App.Editor;

/// <summary>Shows the document, handles zooming and panning, and turns mouse gestures into tool actions.</summary>
public sealed class EditorCanvas : Control
{
    private readonly EditorDocument _document;
    private readonly EditorOptions _options;
    // Never disposed by hand: the render thread may still be drawing it.
    private SKImage? _image;
    private SKImage? _baseImage;
    private double _screenScale = 1;
    private SKBitmap? _baseSource;
    private Viewport _viewport = new(1, 0, 0);
    private bool _autoFit = true;
    private Drag? _drag;
    private Point? _panFrom;
    private readonly ObjectSelection _selection;
    // Text and speech bubbles stay adjustable until they are confirmed in the panel.
    private Drag? _placement;
    private int? _editing;
    private Tool _tool = Tool.Shape;
    private Point? _pointer;

    private IReadOnlyList<SKRectI> _suggestions = [];

    public EditorCanvas(EditorDocument document, EditorOptions options)
    {
        _document = document;
        _options = options;
        _selection = new ObjectSelection(document);
        ClipToBounds = true;
        Focusable = true;
        document.Changed += OnDocumentChanged;
    }

    public event Action? Committed;
    public event Action<SKColor>? ColorPicked;
    public event Action<int>? Browse;
    public event Action? StatusChanged;
    public event Action? SelectionChanged;
    /// <summary>A text or speech bubble was double-clicked.</summary>
    public event Action<TextualObject>? EditRequested;

    /// <summary>Areas proposed for redaction. Only displayed, the image itself stays unchanged.</summary>
    public IReadOnlyList<SKRectI> Suggestions
    {
        get => _suggestions;
        set { _suggestions = value; InvalidateVisual(); }
    }

    public bool ShowMagnifier { get; set; } = true;
    public int MagnifierPixels { get; set; } = 32;
    public int MagnifierZoom { get; set; } = 4;
    public double Zoom => _viewport.Zoom;
    public SKPointI? PointerPixel { get; private set; }
    public SKSizeI? SelectionSize => _drag == null ? null
        : new SKSizeI((int)Math.Abs(_drag.End.X - _drag.Start.X), (int)Math.Abs(_drag.End.Y - _drag.Start.Y));

    public Tool Tool
    {
        get => _tool;
        set
        {
            _tool = value;
            _drag = null;
            _editing = null;
            _selection.Select(null);
            _placement = !NeedsPanel(value) || _image == null ? null
                : value == Tool.Text ? new Drag(new SKPoint(_image.Width / 4f, _image.Height / 2f))
                : new Drag(new SKPoint(_image.Width / 3f, _image.Height * .7f), new SKPoint(_image.Width / 2f, _image.Height / 3f));
            Cursor = new Cursor(value switch { Tool.View => StandardCursorType.Hand, Tool.Select => StandardCursorType.Arrow, _ => StandardCursorType.Cross });
            SelectionChanged?.Invoke();
            InvalidateVisual();
        }
    }

    public void FitToWindow(bool enlarge = false)
    {
        _autoFit = true;
        if (_image != null && Bounds.Width > 0)
            _viewport = Viewport.Fit(_image.Width, _image.Height, Bounds.Width, Bounds.Height, enlarge ? Viewport.MaxZoom : 1);
        Refresh();
    }

    public void SetZoom(double zoom) => ZoomAt(zoom, new Point(Bounds.Width / 2, Bounds.Height / 2));

    /// <summary>Tools whose content is entered in the text panel.</summary>
    public static bool NeedsPanel(Tool tool) => tool is Tool.Text or Tool.Bubble;

    public void CommitPlacement()
    {
        if (_placement != null) Commit(Tool, _placement, _editing);
    }

    public EditorObject? SelectedObject => _selection.Selected;
    public int? SelectedIndex => _selection.Index;

    /// <summary>Continues editing an existing object. The matching tool must be active.</summary>
    public void BeginEdit(int index)
    {
        _editing = index;
        _placement = _document.Objects[index] switch
        {
            TextObject t => new Drag(t.At),
            BubbleObject b => new Drag(b.Tip, b.At),
            _ => null,
        };
        InvalidateVisual();
    }

    public void ChangeSelected(Func<EditorObject, EditorObject> change, string kind)
    {
        if (_selection.Index is not { } index) return;
        var before = _document.Current;
        _document.Replace(index, change(_document.Objects[index]), (kind, index));
        if (!ReferenceEquals(before, _document.Current)) Committed?.Invoke();
    }

    public void DeleteSelected()
    {
        if (_selection.Index is not { } index) return;
        _selection.Select(null);
        _document.RemoveAt(index);
        SelectionChanged?.Invoke();
        Committed?.Invoke();
    }

    public void Deselect()
    {
        _selection.Select(null);
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    private void ZoomAt(double zoom, Point at)
    {
        _autoFit = false;
        SetViewport(_viewport.ZoomAt(zoom, at.X, at.Y));
    }

    private void SetViewport(Viewport v)
    {
        _viewport = _image == null ? v : v.Constrain(_image.Width, _image.Height, Bounds.Width, Bounds.Height);
        Refresh();
    }

    private void Refresh()
    {
        InvalidateVisual();
        StatusChanged?.Invoke();
    }

    private void OnDocumentChanged()
    {
        var sizeChanged = _image?.Width != _document.Current?.Width || _image?.Height != _document.Current?.Height;
        _image = _document.Current == null ? null : SKImage.FromBitmap(_document.Current);
        if (!ReferenceEquals(_baseSource, _document.Base))
        {
            _baseSource = _document.Base;
            _baseImage = _baseSource == null ? null : ReferenceEquals(_baseSource, _document.Current) ? _image : SKImage.FromBitmap(_baseSource);
        }
        _drag = null;
        _editing = null;
        _selection.Validate();
        if (_autoFit && sizeChanged) FitToWindow();
        else SetViewport(_viewport);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_autoFit) FitToWindow();
        else SetViewport(_viewport);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (_image == null) return;
        var at = e.GetPosition(this);
        var button = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        if (button is PointerUpdateKind.RightButtonPressed or PointerUpdateKind.MiddleButtonPressed)
        {
            // Panning aborts a running gesture and never triggers a tool.
            _drag = null;
            _panFrom = at;
        }
        else if (button == PointerUpdateKind.LeftButtonPressed && _panFrom == null)
        {
            if (Tool == Tool.View) Browse?.Invoke(at.X > Bounds.Width / 2 ? 1 : -1);
            else if (Tool == Tool.Select) PressSelect(_viewport.ToImage(at.X, at.Y), e.ClickCount);
            else
            {
                _drag = new Drag(_viewport.ToImage(at.X, at.Y));
                Track(_drag.Start);
            }
        }
        e.Pointer.Capture(this);
        Refresh();
    }

    private void PressSelect(SKPoint p, int clicks)
    {
        _selection.Press(p, Zoom);
        SelectionChanged?.Invoke();
        if (clicks != 2 || _selection.Selected is not TextualObject text) return;
        _selection.Cancel();
        EditRequested?.Invoke(text);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        _pointer = at;
        var p = _viewport.ToImage(at.X, at.Y);
        var pixel = new SKPointI((int)Math.Floor(p.X), (int)Math.Floor(p.Y));
        PointerPixel = _image != null && pixel.X >= 0 && pixel.Y >= 0 && pixel.X < _image.Width && pixel.Y < _image.Height ? pixel : null;
        if (_panFrom is { } from)
        {
            _panFrom = at;
            _autoFit = false;
            SetViewport(_viewport with { OffsetX = _viewport.OffsetX + at.X - from.X, OffsetY = _viewport.OffsetY + at.Y - from.Y });
            return;
        }
        _selection.Move(p);
        if (_drag != null)
        {
            _drag.MoveTo(p);
            Track(p);
        }
        Refresh();
    }

    private void Track(SKPoint p)
    {
        if (Tool == Tool.Text) _placement = new Drag(p);
        if (Tool == Tool.Bubble && _drag is { IsClick: false }) _placement = new Drag(_drag.Start, p);
        if (Tool == Tool.Pipette && _document.Current is { } b && p.X >= 0 && p.Y >= 0 && p.X < b.Width && p.Y < b.Height)
            ColorPicked?.Invoke(b.GetPixel((int)p.X, (int)p.Y));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton != MouseButton.Left) _panFrom = null;
        else if (_drag is { } drag)
        {
            _drag = null;
            if (!NeedsPanel(Tool)) Commit(Tool, drag);
        }
        else if (_selection.Release()) Committed?.Invoke();
        e.Pointer.Capture(null);
        Refresh();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        CancelDrag();
        _panFrom = null;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        PointerPixel = null;
        Refresh();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var delta = e.Delta;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) ZoomAt(_viewport.Zoom * Math.Pow(1.2, delta.Y), e.GetPosition(this));
        else if (Tool == Tool.View) { if (delta.Y != 0) Browse?.Invoke(delta.Y < 0 ? 1 : -1); }
        else
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) delta = new Vector(delta.Y, delta.X);
            _autoFit = false;
            SetViewport(_viewport with { OffsetX = _viewport.OffsetX + delta.X * 60, OffsetY = _viewport.OffsetY + delta.Y * 60 });
        }
        e.Handled = true;
    }

    public void CancelDrag()
    {
        _drag = null;
        _selection.Cancel();
        InvalidateVisual();
    }

    public bool IsDragging => _drag != null || _selection.Moving != null;

    private void Commit(Tool tool, Drag drag, int? replace = null)
    {
        if (ToolActions.Commit(_document, tool, drag, _options, Zoom, replace)) Committed?.Invoke();
    }

    /// <summary>All objects while one is being drawn, moved or edited; null if the finished image can be shown.</summary>
    private IReadOnlyList<EditorObject>? UnfinishedObjects()
    {
        if (_selection.Moving is { } moving) return moving;
        if ((_drag ?? _placement) == null) return null;
        var preview = NeedsPanel(Tool) ? PlacedText()
            : ToolActions.CreateObject(Tool, _drag!, _options, _document.Objects, _image!.Width, _image.Height);
        if (preview == null && _editing == null) return null;
        var objects = _document.Objects.ToList();
        if (_editing is { } index) objects.RemoveAt(index);
        if (preview != null) objects.Insert(_editing ?? objects.Count, preview);
        return objects;
    }

    /// <summary>The text or speech bubble that is being entered. A pale placeholder shows its place while it is empty.</summary>
    internal TextualObject? PlacedText()
    {
        if (_placement == null || _image == null || !NeedsPanel(Tool)) return null;
        var text = ToolActions.CreateObject(Tool, _placement, _options, _document.Objects, _image.Width, _image.Height, TextPanel.Placeholder) as TextualObject;
        if (text == null || _options.TextContent.Length > 0) return text;
        var color = text.Style.Color;
        return text with { Style = text.Style with { Color = color.WithAlpha((byte)(color.Alpha / 2)) } };
    }

    public override void Render(DrawingContext context)
    {
        _screenScale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        // A recorded picture is immutable, so nothing the UI changes later can disturb the render thread.
        using var recorder = new SKPictureRecorder();
        Draw(recorder.BeginRecording(SKRect.Create((float)Bounds.Width, (float)Bounds.Height)));
        context.Custom(new PictureOperation(recorder.EndRecording(), new Rect(Bounds.Size)));
    }

    private void Draw(SKCanvas c)
    {
        var dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        DrawCheckerboard(c, dark);
        if (_image == null) return;

        c.Save();
        c.Translate((float)_viewport.OffsetX, (float)_viewport.OffsetY);
        c.Scale((float)Zoom);
        c.ClipRect(SKRect.Create(_image.Width, _image.Height));
        var unfinished = UnfinishedObjects();
        c.DrawImage(unfinished == null ? _image : _baseImage, 0, 0, Sampling(Zoom * _screenScale));
        if (unfinished != null) ObjectRenderer.Draw(c, unfinished, _image.Width, _image.Height);
        if (_drag != null) ToolActions.PreviewArea(c, Tool, _drag, _options, _image.Width, _image.Height, Zoom);
        DrawSuggestions(c);
        c.Restore();
        DrawSelection(c);
        if (ShowMagnifier && Tool is not (Tool.Text or Tool.Bubble or Tool.Select or Tool.View) && PointerPixel is { } pixel) DrawMagnifier(c, pixel);
    }

    /// <summary>Hard pixels are only correct if each one covers the same number of screen pixels, or many of them.</summary>
    internal static SKSamplingOptions Sampling(double screenPixels) => screenPixels switch
    {
        < .999 => new(SKFilterMode.Linear, SKMipmapMode.Linear),
        >= 3 => new(SKFilterMode.Nearest),
        _ when Math.Abs(screenPixels - Math.Round(screenPixels)) < .001 => new(SKFilterMode.Nearest),
        _ => ImageOps.Smooth,
    };

    /// <summary>Not clipped to the image, so handles at its edge stay reachable.</summary>
    private void DrawSelection(SKCanvas c)
    {
        c.Save();
        c.Translate((float)_viewport.OffsetX, (float)_viewport.OffsetY);
        c.Scale((float)Zoom);
        _selection.Draw(c, Zoom);
        var px = (float)(1 / Zoom);
        if (PlacedText() is { } text) Core.Imaging.Drawing.DashedFrame(c, SKRect.Inflate(text.Bounds, 4 * px, 4 * px), px);
        c.Restore();
    }

    private void DrawSuggestions(SKCanvas c)
    {
        using var fill = new SKPaint { Color = new SKColor(255, 60, 60, 70) };
        using var pen = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.Red, StrokeWidth = (float)(2 / Zoom) };
        foreach (var area in _suggestions)
        {
            c.DrawRect(area, fill);
            c.DrawRect(area, pen);
        }
    }

    private void DrawCheckerboard(SKCanvas c, bool dark)
    {
        const int size = 16;
        c.Clear(dark ? new SKColor(32, 32, 32) : SKColors.White);
        using var tile = new SKPaint { Color = dark ? new SKColor(44, 44, 44) : new SKColor(225, 225, 225) };
        for (var y = 0; y * size < Bounds.Height; y++)
            for (var x = y % 2; x * size < Bounds.Width; x += 2)
                c.DrawRect(x * size, y * size, size, size, tile);
    }

    private void DrawMagnifier(SKCanvas c, SKPointI pixel)
    {
        const int margin = 8;
        var size = MagnifierPixels * MagnifierZoom;
        var box = SKRect.Create((float)Bounds.Width - size - margin, margin, size, size);
        if (_pointer is { } p && box.Contains((float)p.X, (float)p.Y)) box.Offset(0, size + 2 * margin); // get out of the way
        var half = MagnifierPixels / 2;
        c.Save();
        c.ClipRect(box);
        c.Clear(SKColors.Magenta);
        c.Translate(box.Left, box.Top);
        c.Scale(MagnifierZoom);
        c.DrawImage(_image, half - pixel.X, half - pixel.Y, new SKSamplingOptions(SKFilterMode.Nearest));
        c.Restore();
        using var pen = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.Gray };
        c.DrawRect(box, pen);
        pen.Color = SKColors.Red;
        c.DrawRect(SKRect.Create(box.Left + half * MagnifierZoom, box.Top + half * MagnifierZoom, MagnifierZoom, MagnifierZoom), pen);
    }

    private sealed class PictureOperation(SKPicture picture, Rect bounds) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => bounds.Contains(p);
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() => picture.Dispose();

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            lease.SkCanvas.Save();
            lease.SkCanvas.ClipRect(SKRect.Create((float)bounds.Width, (float)bounds.Height));
            lease.SkCanvas.DrawPicture(picture);
            lease.SkCanvas.Restore();
        }
    }
}
