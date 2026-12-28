using Clippy.Core.Capture;
using Clippy.Core.Recognition;

namespace Clippy.Core.Tests;

public sealed class AccessKeyTests
{
    // Put together here, so that scanners do not take the made-up examples for real keys.
    [Theory]
    [InlineData("gh", "p_0a1B2c3D4e5F6g7H8i9J")]
    [InlineData("key: sk", "-proj-0a1B2c3D4e5F6g7H8i9J")]
    [InlineData("AK", "IA0123456789ABCDEF")]
    [InlineData("-----BEGIN OPENSSH PRI", "VATE KEY-----\nabc")]
    [InlineData("git clone https://ich:geh", "eim@example.org/x.git")]
    [InlineData("Bearer ey", "JhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.c2ln")]
    public void Finds_keys(string start, string end) => Assert.True(AccessKeys.IsIn(start + end));

    [Theory]
    [InlineData("656cf3ebc1c348ed49ddad4d5c14f537d0a1b2c3")] // commit
    [InlineData("var password = parser.Next();")]
    [InlineData("sk-fading-circle-container-large")]
    [InlineData("https://example.org:8080/a@b?x=1:2")]
    [InlineData("Termin um 10:30 mit anna@example.org")]
    [InlineData("-----BEGIN PUBLIC KEY-----")]
    [InlineData("550e8400-e29b-41d4-a716-446655440000")]
    [InlineData("")]
    public void Leaves_ordinary_text_alone(string text) => Assert.False(AccessKeys.IsIn(text));

    [Fact]
    public void Long_texts_are_examined_quickly()
    {
        var text = string.Concat(Enumerable.Repeat("https://a-b.c:80/eyJ-sk-abc def ", 100_000));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(AccessKeys.IsIn(text));
        Assert.True(AccessKeys.IsIn(text + "gh" + "p_0a1B2c3D4e5F6g7H8i9J"));
        Assert.True(watch.ElapsedMilliseconds < 3000, watch.ElapsedMilliseconds + " ms");
    }

    [Theory]
    [InlineData("keepassxc", "KeePassXC.exe", true)]
    [InlineData("gnome-terminal-", "gnome-terminal-server", true)] // shortened by Linux
    [InlineData("code", "codeium", false)]
    [InlineData(null, "x", false)]
    public void Program_names(string? process, string name, bool expected) => Assert.Equal(expected, SourceProcesses.Is(process, name));
}
