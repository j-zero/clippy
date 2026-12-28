using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Platform.Storage;
using Clippy.Core.Config;

namespace Clippy.App.Windows;

/// <summary>Small building blocks of the text windows.</summary>
internal static class Controls
{
    public static Button Button(string text, Action run, string? tip = null) => Prepare(new Button { Content = text }, run, tip);

    public static Button Tool(string icon, string tip, Action run)
    {
        var button = Prepare(new Button { Content = Icons.Create(icon) }, run, tip);
        button.Classes.Add("tool");
        return button;
    }

    /// <summary>For switches such as ".*" in search fields.</summary>
    public static ToggleButton Toggle(object content, string tip, Action changed, bool on = false)
    {
        var button = new ToggleButton { Content = content, IsChecked = on, Focusable = false };
        if (content is string) button.Padding = new(7, 5);
        else button.Classes.Add("tool");
        ToolTip.SetTip(button, tip);
        button.IsCheckedChanged += (_, _) => changed();
        return button;
    }

    public static bool On(ToggleButton button) => button.IsChecked == true;

    /// <summary>Asks for a file name and returns null if the user cancels.</summary>
    public static async Task<string?> PickTextFileAsync(this Window window, string folder)
    {
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = Path.GetFileName(AppPaths.NewFileName(folder, ".txt", DateTime.Now)),
            SuggestedStartLocation = await window.StorageProvider.TryGetFolderFromPathAsync(folder),
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType("Textdatei") { Patterns = ["*.txt"] }, FilePickerFileTypes.All],
        });
        return file?.TryGetLocalPath();
    }

    private static Button Prepare(Button button, Action run, string? tip)
    {
        button.Focusable = false; // keeps the selection in the text
        if (tip != null) ToolTip.SetTip(button, tip);
        button.Click += (_, _) => run();
        return button;
    }
}
