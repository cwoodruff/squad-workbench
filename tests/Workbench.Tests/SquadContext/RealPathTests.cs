using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>The realpath used for the working directory and every walk (WB-023).</summary>
public sealed class RealPathTests : IDisposable
{
    private readonly ProjectTree _tree = new();

    public void Dispose() => _tree.Dispose();

    [Fact]
    public void APlainPathIsUnchanged()
    {
        var folder = _tree.Dir("a", "b");

        Assert.Equal(folder, RealPath.Resolve(folder));
    }

    [Fact]
    public void LinksAlongThePathAreFollowed()
    {
        var target = _tree.Dir("target", "inner");
        Directory.CreateSymbolicLink(Path.Combine(_tree.Home, "link"), Path.Combine(_tree.Home, "target"));

        Assert.Equal(target, RealPath.Resolve(Path.Combine(_tree.Home, "link", "inner")));
    }

    [Fact]
    public void ARelativeLinkIsResolvedFromItsOwnDirectory()
    {
        var target = _tree.Dir("target");
        Directory.CreateSymbolicLink(Path.Combine(_tree.Dir("links"), "rel"), Path.Combine("..", "target"));

        Assert.Equal(target, RealPath.Resolve(Path.Combine(_tree.Home, "links", "rel")));
    }

    /// <summary><c>..</c> after a link leaves the link's target, as POSIX realpath does.</summary>
    [Fact]
    public void DotDotAppliesToTheResolvedDirectory()
    {
        var targetParent = _tree.Dir("deep", "parent");
        _tree.Dir("deep", "parent", "child");
        Directory.CreateSymbolicLink(Path.Combine(_tree.Dir("links"), "child"), Path.Combine(targetParent, "child"));

        Assert.Equal(targetParent, RealPath.Resolve(Path.Combine(_tree.Home, "links", "child", "..")));
        Assert.Equal(_tree.Home, RealPath.Resolve(Path.Combine(_tree.Home, "links", ".", "..")));
    }

    [Fact]
    public void ALinkLoopIsRefused()
    {
        var links = _tree.Dir("loop");
        Directory.CreateSymbolicLink(Path.Combine(links, "a"), Path.Combine(links, "b"));
        Directory.CreateSymbolicLink(Path.Combine(links, "b"), Path.Combine(links, "a"));

        Assert.Throws<IOException>(() => RealPath.Resolve(Path.Combine(links, "a")));
    }

    [Theory]
    [InlineData("relative")]
    [InlineData(".")]
    [InlineData("..")]
    public void ARelativePathIsRefused(string path) =>
        Assert.Throws<ArgumentException>(() => RealPath.Resolve(path));
}
