using Clippy.Core.Editing;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.Core.Tests;

public class ObjectTests
{
    private static EditorDocument Document()
    {
        var doc = new EditorDocument();
        doc.Set(ImageOps.Redact(ImageOps.New(100, 80), new SKRectI(0, 0, 100, 80), SKColors.White));
        return doc;
    }

    private static MarkerObject Marker(int x, int y) => new(new(x, y), new(x + 10, y + 10), SKColors.Yellow);

    [Fact]
    public void Objects_can_be_changed_and_undone_without_touching_the_image()
    {
        using var doc = Document();
        doc.Add(Marker(10, 10));
        Assert.Equal(SKColors.Yellow, doc.Current!.GetPixel(15, 15));
        Assert.Equal(SKColors.White, doc.Base!.GetPixel(15, 15));
        doc.Replace(0, doc.Objects[0].MovedBy(new(40, 0)));
        Assert.Equal((SKColors.White, SKColors.Yellow), (doc.Current.GetPixel(15, 15), doc.Current.GetPixel(55, 15)));
        doc.Undo();
        Assert.Equal(SKColors.Yellow, doc.Current.GetPixel(15, 15));
        doc.Undo();
        Assert.Empty(doc.Objects);
        Assert.Equal(SKColors.White, doc.Current.GetPixel(15, 15));
        doc.Redo();
        doc.Redo();
        Assert.Equal(SKColors.Yellow, doc.Current.GetPixel(55, 15));
    }

    [Fact]
    public void Redacting_removes_the_objects_below()
    {
        using var doc = Document();
        doc.Add(Marker(10, 10));
        doc.Apply(b => ImageOps.Redact(b, new SKRectI(0, 0, 50, 50), SKColors.Black));
        Assert.Empty(doc.Objects);
        Assert.Equal(SKColors.Black, doc.Base!.GetPixel(15, 15));
        doc.Undo();
        Assert.Single(doc.Objects);
    }

    [Fact]
    public void Cropping_keeps_objects_editable_in_place()
    {
        using var doc = Document();
        doc.Add(Marker(30, 30));
        doc.Crop(new SKRectI(20, 20, 60, 60));
        Assert.Equal(new SKRect(10, 10, 20, 20), Assert.Single(doc.Objects).Bounds);
        Assert.Equal(SKColors.Yellow, doc.Current!.GetPixel(15, 15));
    }

    [Fact]
    public void Merged_changes_form_one_undo_step()
    {
        using var doc = Document();
        doc.Add(Marker(10, 10));
        for (var i = 0; i < 5; i++) doc.Replace(0, doc.Objects[0].MovedBy(new(1, 0)), "nudge");
        doc.Replace(0, doc.Objects[0]); // no change, no step
        Assert.Equal(15, doc.Objects[0].Bounds.Left);
        doc.Undo();
        Assert.Equal(10, doc.Objects[0].Bounds.Left);
        doc.Undo();
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public void Hits_are_what_is_visible()
    {
        var frame = new ShapeObject(ShapeKind.Rectangle, new(10, 10), new(60, 60), SKColors.Red, 2, 0);
        Assert.True(frame.IsHit(new(10, 30), 3));
        Assert.True(frame.IsHit(new(12.5f, 30), 3));
        Assert.False(frame.IsHit(new(35, 35), 3));
        var text = new TextObject("Hallo Welt", new(20, 40), new TextStyle { Size = 20 });
        Assert.True(text.IsHit(new(text.Bounds.MidX, text.Bounds.MidY), 1));
        Assert.False(text.IsHit(new(text.Bounds.Right + 20, 40), 3));
        Assert.True(new SpotlightObject(new(0, 0), new(20, 20)).IsHit(new(20, 10), 3));
    }

    [Fact]
    public void Steps_are_numbered_automatically()
    {
        using var doc = Document();
        var o = new EditorOptions();
        for (var i = 0; i < 3; i++) ToolActions.Commit(doc, Tool.Step, new Drag(new(20 + i * 20, 20)), o, 1);
        doc.RemoveAt(0);
        ToolActions.Commit(doc, Tool.Step, new Drag(new(20, 60)), o, 1);
        o.NextStep = 1;
        ToolActions.Commit(doc, Tool.Step, new Drag(new(50, 60)), o, 1);
        Assert.Equal([2, 3, 4, 1], doc.Objects.Cast<StepObject>().Select(s => s.Number));
    }

    [Fact]
    public void Two_spotlights_do_not_darken_each_other()
    {
        using var doc = Document();
        doc.Add(new SpotlightObject(new(5, 5), new(35, 35)));
        doc.Add(new SpotlightObject(new(50, 5), new(90, 35)));
        Assert.Equal((SKColors.White, SKColors.White), (doc.Current!.GetPixel(20, 20), doc.Current.GetPixel(70, 20)));
        Assert.InRange(doc.Current.GetPixel(20, 60).Red, 90, 120);
    }

    [Fact]
    public void An_underline_stays_horizontal()
    {
        var line = (UnderlineObject)new UnderlineObject(new(0, 5), new(20, 5), SKColors.Red, 2).WithHandle(1, new(30, 9));
        Assert.Equal((9f, 9f), (line.From.Y, line.To.Y));
    }
}
