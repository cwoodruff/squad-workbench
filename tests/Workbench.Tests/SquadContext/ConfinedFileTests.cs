using System.Text;
using Workbench.Core.IO;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// Every Squad tab file is read through <see cref="ConfinedFile"/>: resolved with realpath, kept
/// inside the accepted root, opened only as a regular file, and checked again on the open handle
/// (WB-051, SEC-07, M3 design review 1b and risks 6 and 7).
/// </summary>
public sealed class ConfinedFileTests : IDisposable
{
    private static readonly TimeSpan HangBound = TimeSpan.FromSeconds(5);

    private static readonly string[] ConfigSegments = [".squad", "config.json"];

    private readonly SquadTree _tree = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    [Fact]
    public async Task ARegularFileInsideTheRootIsRead()
    {
        _tree.WriteSquadFile("config.json", "{}");

        var read = Assert.IsType<ConfinedRead.Found>(await Read(ConfigSegments));

        Assert.Equal("{}", Encoding.UTF8.GetString(read.Bytes));
        Assert.False(read.Truncated);
    }

    [Fact]
    public async Task AMissingFileOrFolderIsAbsent()
    {
        Assert.IsType<ConfinedRead.Absent>(await Read(ConfigSegments));

        _tree.SquadDirectory();
        Assert.IsType<ConfinedRead.Absent>(await Read(ConfigSegments));
    }

    /// <summary>SEC-07 refuses links that leave the root, not links: one that stays inside is followed.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task LinksThatStayInsideTheRootAreFollowed()
    {
        var real = Directory.CreateDirectory(Path.Combine(_tree.Project, "real-squad")).FullName;
        File.WriteAllText(Path.Combine(real, "actual.json"), "{}");
        File.CreateSymbolicLink(Path.Combine(real, "config.json"), Path.Combine(real, "actual.json"));
        Directory.CreateSymbolicLink(_tree.SquadPath, real);

        var read = Assert.IsType<ConfinedRead.Found>(await Read(ConfigSegments));

        Assert.Equal("{}", Encoding.UTF8.GetString(read.Bytes));
    }

    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task AFileLinkedOutsideTheRootIsRefused()
    {
        File.CreateSymbolicLink(Path.Combine(_tree.SquadDirectory(), "config.json"), Path.Combine(_tree.Outside, "config.json"));

        var read = await Read(ConfigSegments);

        Assert.Equal(new ConfinedRead.Refused(ConfinementReason.OutsideRoot), read);
    }

    /// <summary>A link whose target does not exist is still refused when it points outside: nothing is created later through it.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ADanglingLinkOutsideTheRootIsRefused()
    {
        File.CreateSymbolicLink(Path.Combine(_tree.SquadDirectory(), "config.json"), Path.Combine(_tree.Outside, "missing.json"));

        Assert.Equal(new ConfinedRead.Refused(ConfinementReason.OutsideRoot), await Read(ConfigSegments));
    }

    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task AParentFolderLinkedOutsideTheRootIsRefused()
    {
        Directory.CreateSymbolicLink(_tree.SquadPath, _tree.Outside);

        Assert.Equal(new ConfinedRead.Refused(ConfinementReason.OutsideRoot), await Read(ConfigSegments));
    }

    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task AParentFolderJunctionOutsideTheRootIsRefusedOnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Directory junctions exist only on Windows.");
        SquadTree.CreateJunction(_tree.SquadPath, _tree.Outside);

        Assert.Equal(new ConfinedRead.Refused(ConfinementReason.OutsideRoot), await Read(ConfigSegments));
    }

    /// <summary>
    /// Risk 6: <c>.squad</c> is a real folder when the path is checked and a link out of the root
    /// when the file is opened. The open follows the folder link (only the file itself is opened
    /// without following links), so only the check on the open handle catches it.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task AFolderSwappedForALinkBetweenTheCheckAndTheOpenIsRefused()
    {
        _tree.WriteSquadFile("config.json", "{}");
        var swapped = false;

        ConfinedRead read;
        using (ConfinedFile.UseBeforeOpen(_ =>
        {
            Directory.Move(_tree.SquadPath, Path.Combine(_tree.Project, "moved-away"));
            Directory.CreateSymbolicLink(_tree.SquadPath, _tree.Outside);
            swapped = true;
        }))
        {
            read = await Read(ConfigSegments);
        }

        Assert.True(swapped);
        Assert.Equal(new ConfinedRead.Refused(ConfinementReason.ChangedDuringOpen), read);
    }

    /// <summary>The file itself swapped for a link just before the open: the no-follow open refuses it.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task AFileSwappedForALinkBetweenTheCheckAndTheOpenIsRefused()
    {
        var path = _tree.WriteSquadFile("config.json", "{}");

        ConfinedRead read;
        using (ConfinedFile.UseBeforeOpen(_ =>
        {
            File.Delete(path);
            File.CreateSymbolicLink(path, Path.Combine(_tree.Outside, "config.json"));
        }))
        {
            read = await Read(ConfigSegments);
        }

        Assert.IsType<ConfinedRead.Refused>(read);
    }

    /// <summary>
    /// Risk 6: a FIFO (on Windows a Unix domain socket file) named like a Squad file is refused
    /// and never opened in a way that blocks.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ASpecialFileIsRefusedWithoutHanging()
    {
        var path = Path.Combine(_tree.SquadDirectory(), "team.md");
        using var special = SquadTree.CreateSpecialFile(path);

        var read = Task.Run(() => Read([".squad", "team.md"]), Ct);
        var finished = await Task.WhenAny(read, Task.Delay(HangBound, Ct)) == read;
        if (!finished)
        {
            using (new FileStream(path, FileMode.Open, FileAccess.Write))
            {
            }

            await read.WaitAsync(HangBound, Ct);
        }

        Assert.True(finished, $"The read was still blocked on the special file after {HangBound}.");
        Assert.Equal(new ConfinedRead.Refused(ConfinementReason.NotRegularFile), await read);
    }

    /// <summary>When the system cannot say where the opened file is, the file is not read.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task AnOpenedFileWhosePathCannotBeConfirmedIsRefused()
    {
        _tree.WriteSquadFile("config.json", "{}");

        ConfinedRead read;
        using (OpenedFilePath.Use(_ => throw new IOException("no answer")))
        {
            read = await Read(ConfigSegments);
        }

        Assert.Equal(new ConfinedRead.Refused(ConfinementReason.Unverifiable), read);
    }

    [Fact]
    public async Task AFileDeletedBeforeTheOpenIsAbsent()
    {
        var path = _tree.WriteSquadFile("config.json", "{}");

        ConfinedRead read;
        using (ConfinedFile.UseBeforeOpen(_ => File.Delete(path)))
        {
            read = await Read(ConfigSegments);
        }

        Assert.IsType<ConfinedRead.Absent>(read);
    }

    [Fact]
    public async Task ADanglingLinkInsideTheRootIsAbsent()
    {
        File.CreateSymbolicLink(Path.Combine(_tree.SquadDirectory(), "config.json"), Path.Combine(_tree.SquadPath, "missing.json"));

        Assert.IsType<ConfinedRead.Absent>(await Read(ConfigSegments));
    }

    [Fact]
    public async Task AFolderWithTheFileNameIsRefused()
    {
        Directory.CreateDirectory(Path.Combine(_tree.SquadDirectory(), "config.json"));

        Assert.Equal(new ConfinedRead.Refused(ConfinementReason.NotRegularFile), await Read(ConfigSegments));
    }

    [Fact]
    public async Task ALinkLoopIsRefused()
    {
        var squad = _tree.SquadDirectory();
        File.CreateSymbolicLink(Path.Combine(squad, "a"), Path.Combine(squad, "b"));
        File.CreateSymbolicLink(Path.Combine(squad, "b"), Path.Combine(squad, "a"));
        File.CreateSymbolicLink(Path.Combine(squad, "config.json"), Path.Combine(squad, "a"));

        Assert.Equal(new ConfinedRead.Refused(ConfinementReason.Unverifiable), await Read(ConfigSegments));
    }

    public static TheoryData<string> BadSegments =>
    [
        "",
        ".",
        "..",
        "a/b",
        "a\\b",
        "C:x",
        "nul\0byte",
        "line\nfeed",
        new string('a', 256),
    ];

    /// <summary>Risk 8: no part of a path is taken from outside the fixed list, so a traversal segment is a programming error.</summary>
    [Theory]
    [MemberData(nameof(BadSegments))]
    [Trait("Security", "SEC-06")]
    public async Task ASegmentThatIsNotAPlainNameThrows(string segment)
    {
        _tree.SquadDirectory();

        await Assert.ThrowsAsync<ArgumentException>(() => Read([".squad", segment]));
    }

    [Fact]
    public async Task ARelativeRootThrows()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => ConfinedFile.ReadAsync("project", ConfigSegments, 16, Ct));
    }

    [Fact]
    public async Task ALongerFileIsTruncatedOnACharacterBoundary()
    {
        // "é" is two bytes: a cap of 4 falls inside the third one.
        _tree.WriteSquadFile("team.md", "aéé");

        var read = Assert.IsType<ConfinedRead.Found>(await ConfinedFile.ReadAsync(_tree.Project, [".squad", "team.md"], 4, Ct));

        Assert.True(read.Truncated);
        Assert.Equal("aé", Encoding.UTF8.GetString(read.Bytes));
    }

    [Fact]
    public async Task AFileOfExactlyTheCapIsNotTruncated()
    {
        _tree.WriteSquadFile("team.md", "abcd");

        var read = Assert.IsType<ConfinedRead.Found>(await ConfinedFile.ReadAsync(_tree.Project, [".squad", "team.md"], 4, Ct));

        Assert.False(read.Truncated);
        Assert.Equal("abcd", Encoding.UTF8.GetString(read.Bytes));
    }

    [Theory]
    [InlineData("/a/b", "/a", true)]
    [InlineData("/a", "/a", true)]
    [InlineData("/a/", "/a", true)]
    [InlineData("/ab", "/a", false)]
    [InlineData("/a", "/a/b", false)]
    [InlineData("/x/y", "/", true)]
    public void InsideMeansTheRootOrBelowIt(string path, string root, bool inside)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths.");

        Assert.Equal(inside, ConfinedFile.IsInside(path, root));
    }

    [Theory]
    [InlineData(@"C:\a\b", @"C:\a", true)]
    [InlineData(@"C:\a", @"C:\a", true)]
    [InlineData(@"C:\a\", @"C:\a", true)]
    [InlineData(@"c:\A\b", @"C:\a", true)]
    [InlineData(@"C:\ab", @"C:\a", false)]
    [InlineData(@"C:\a", @"C:\a\b", false)]
    [InlineData(@"C:\x\y", @"C:\", true)]
    [InlineData(@"D:\a\b", @"C:\a", false)]
    [InlineData(@"D:\x", @"C:\", false)]
    public void InsideMeansTheRootOrBelowItOnWindows(string path, string root, bool inside)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows paths.");

        Assert.Equal(inside, ConfinedFile.IsInside(path, root));
    }

    private Task<ConfinedRead> Read(IReadOnlyList<string> segments) =>
        ConfinedFile.ReadAsync(_tree.Project, segments, 1024, Ct);
}
