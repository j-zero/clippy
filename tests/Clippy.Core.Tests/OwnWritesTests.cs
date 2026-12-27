using Clippy.Core.Capture;

namespace Clippy.Core.Tests;

public class OwnWritesTests
{
    [Fact]
    public void Own_content_is_foreign_again_after_something_else_was_copied()
    {
        var own = new OwnWrites();
        Assert.False(own.IsOwn("a"u8, own.Version));
        own.Written("a"u8);
        Assert.True(own.IsOwn("a"u8, own.Version));
        Assert.True(own.IsOwn("a"u8, own.Version));
        Assert.False(own.IsOwn("b"u8, own.Version));
        Assert.False(own.IsOwn("a"u8, own.Version));
    }

    [Fact]
    public void A_write_during_a_read_is_not_forgotten()
    {
        var own = new OwnWrites();
        var before = own.Version;
        own.Written("neu"u8);
        Assert.False(own.IsOwn("alt"u8, before));
        Assert.True(own.IsOwn("neu"u8, own.Version));
    }
}
