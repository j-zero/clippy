using Clippy.Core.Config;

namespace Clippy.Core.Capture;

public enum EditorOpening { None, Minimized, Normal }

/// <summary>What to do with a new screenshot. The same rules apply no matter how it was detected.</summary>
public sealed record ScreenshotResponse(bool Notify, bool Save, EditorOpening Editor)
{
    public static ScreenshotResponse From(Settings s)
    {
        var save = s.GetBool("AutoSaveScreenshots");
        var edit = s.GetBool("AutoEditScreenshots") || s.GetBool("AutoEditSnipAndSketch");
        return new ScreenshotResponse(
            // Saving reports itself and an opened editor is visible anyway.
            Notify: !save && !edit && s.GetBool("NotifyScreenshot", true),
            Save: save,
            Editor: edit ? EditorOpening.Normal
                : !save && s.GetBool("OpenWindowMinimizedOnScreenshot") ? EditorOpening.Minimized
                : EditorOpening.None);
    }
}
