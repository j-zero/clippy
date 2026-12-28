using System.Runtime.Versioning;
using System.Text.Json;
using Clippy.App.Platform.Linux;

namespace Clippy.App.Tests;

[SupportedOSPlatform("linux")] // only pure functions, they run everywhere
public class GnomeTests
{
    [Theory]
    [InlineData("@as []", new string[0])]
    [InlineData("['a@b.c']", new[] { "a@b.c" })]
    [InlineData("['a@b.c', 'd-e@f']\n", new[] { "a@b.c", "d-e@f" })]
    public void Reads_the_list_of_extensions(string printed, string[] expected) => Assert.Equal(expected, GnomeExtension.Parse(printed));

    [Fact]
    public void Writes_the_list_so_that_it_can_be_read_again()
    {
        Assert.Equal("[]", GnomeExtension.Format([]));
        Assert.Equal(["a@b.c", "d-e@f"], GnomeExtension.Parse(GnomeExtension.Format(["a@b.c", "d-e@f"])));
    }

    [Fact]
    public void Contains_the_extension()
    {
        var assembly = typeof(GnomeExtension).Assembly;
        using var metadata = JsonDocument.Parse(assembly.GetManifestResourceStream("gnome/metadata.json")!);
        Assert.Equal("clippy@j-zero.de", metadata.RootElement.GetProperty("uuid").GetString());
        Assert.NotNull(assembly.GetManifestResourceStream("gnome/extension.js"));
    }

    [Fact]
    public void Notifications_keep_umlauts() =>
        Assert.Equal("Menü &lt;b&gt; &amp; „x“", LinuxDesktop.EscapeMarkup("Menü <b> & „x“"));
}
