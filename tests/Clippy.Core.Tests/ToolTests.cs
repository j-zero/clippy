using Clippy.Core.Editing;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.Core.Tests;

public class ToolTests
{
    private static Drag Drag(params (float X, float Y)[] points)
    {
        var d = new Drag(new(points[0].X, points[0].Y));
        foreach (var (x, y) in points.Skip(1)) d.MoveTo(new(x, y));
        return d;
    }

    private static EditorDocument Document(SKColor? color = null)
    {
        var doc = new EditorDocument();
        doc.Set(ImageOps.Redact(ImageOps.New(100, 80), new SKRectI(0, 0, 100, 80), color ?? SKColors.White));
        return doc;
    }

    [Fact]
    public void A_click_without_dragging_changes_nothing()
    {
        using var doc = Document();
        foreach (var tool in Enum.GetValues<Tool>().Where(t => t is not (Tool.Paint or Tool.Step)))
            Assert.False(ToolActions.Commit(doc, tool, Drag((5, 5)), new(), 1));
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public void Every_tool_handles_drags_beyond_the_image()
    {
        var o = new EditorOptions { TextContent = "x" };
        foreach (var tool in Enum.GetValues<Tool>())
        {
            using var doc = Document();
            var drag = Drag((-20, 50), (300, -10));
            using (var probe = ImageOps.New(100, 80))
            using (var canvas = new SKCanvas(probe)) ToolActions.PreviewArea(canvas, tool, drag, o, 100, 80, .5);
            ToolActions.Commit(doc, tool, drag, o, 1);
            Assert.NotNull(doc.Current);
        }
    }

    [Fact]
    public void Cut_direction_follows_the_drag()
    {
        using var columns = Document();
        using var rows = Document();
        ToolActions.Commit(columns, Tool.Cut, Drag((10, 10), (30, 12)), new(), 1);
        ToolActions.Commit(rows, Tool.Cut, Drag((10, 10), (12, 30)), new(), 1);
        Assert.Equal((80, 80), (columns.Current!.Width, columns.Current.Height));
        Assert.Equal((100, 60), (rows.Current!.Width, rows.Current.Height));
    }

    [Fact]
    public void Saving_colors_keeps_palettes()
    {
        using var dir = new TempDir();
        var file = dir.Write("Clippy.colors", "{\"Arrow\": \"#80112233\", \"CustomColors\": [\"#000000\"]}");
        var o = new EditorOptions();
        o.LoadColors(file);
        Assert.Equal(new SKColor(0x11, 0x22, 0x33, 0x80), o.Colors["Arrow"]);
        o.Colors["Arrow"] = SKColors.Blue;
        o.SaveColors(file);
        Assert.Contains("CustomColors", File.ReadAllText(file));
        var again = new EditorOptions();
        again.LoadColors(file);
        Assert.Equal(SKColors.Blue, again.Colors["Arrow"]);
    }
}
