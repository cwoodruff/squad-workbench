using Microsoft.Extensions.DependencyInjection;
using Workbench.Core;
using Workbench.Core.IO;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// The Squad tab's documents come from a fixed list by name, a member's only when the roster lists
/// it, confined to the accepted root and capped at 256 KiB (WB-053, FR-14, SEC-06, SEC-07, SEC-09).
/// </summary>
public sealed class SquadDocumentProviderTests : IDisposable
{
    private const string Member = "parker";

    private static readonly TimeSpan HangBound = TimeSpan.FromSeconds(5);

    private readonly SquadTree _tree = new();

    public SquadDocumentProviderTests()
    {
        // Every place a link could lead holds sentinel content, so a leak shows up in the result.
        foreach (var name in new[] { "decisions.md", "routing.md" })
        {
            File.WriteAllText(Path.Combine(_tree.Outside, name), SquadTree.Sentinel);
        }

        WriteMemberFiles(_tree.Outside, Member, SquadTree.Sentinel);
        WriteMemberFiles(_tree.Outside, "member-folder", SquadTree.Sentinel, flat: true);
    }

    /// <summary>Every document kind, with the member a charter or history needs.</summary>
    public static TheoryData<SquadDocumentKind> AllKinds =>
    [
        SquadDocumentKind.Team,
        SquadDocumentKind.Decisions,
        SquadDocumentKind.Routing,
        SquadDocumentKind.Config,
        SquadDocumentKind.Charter,
        SquadDocumentKind.History,
    ];

    public static TheoryData<SquadDocumentKind> TeamKinds =>
    [
        SquadDocumentKind.Team,
        SquadDocumentKind.Decisions,
        SquadDocumentKind.Routing,
        SquadDocumentKind.Config,
    ];

    public static TheoryData<SquadDocumentKind> MemberKinds => [SquadDocumentKind.Charter, SquadDocumentKind.History];

    /// <summary>Ids that are not one plain path segment. Each would fail SEC-11; here the roster is built directly.</summary>
    public static TheoryData<string> NonPlainIds =>
    [
        "..",
        ".",
        "a/b",
        "a\\b",
        "C:x",
        "x:stream",
        "nul\0byte",
        "line\nfeed",
        new string('a', 256),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    /// <summary>Each kind is read from its fixed file in the squad directory (FR-14, SEC-06).</summary>
    [Theory]
    [MemberData(nameof(AllKinds))]
    public async Task EveryDocumentIsReadFromItsFixedFile(SquadDocumentKind kind)
    {
        WriteAllDocuments();

        var found = Assert.IsType<SquadDocumentResult.Found>(await Read(kind));

        Assert.Equal(InsideContent(kind), found.Content);
        Assert.False(found.Truncated);
    }

    /// <summary>With the real roster reader, a member listed in the <c>team.md</c> fixture gets its charter and history.</summary>
    [Theory]
    [MemberData(nameof(MemberKinds))]
    public async Task AMemberOnTheRealRosterIsRead(SquadDocumentKind kind)
    {
        _tree.WriteSquadFile("team.md", File.ReadAllText(RepositoryLayout.PathOf("tests", "fixtures", "squad", "roster", "team.md")));
        WriteMemberFiles(_tree.SquadPath, "fact-checker", "inside");

        var result = await new SquadDocumentProvider(new SquadRosterReader()).ReadAsync(_tree.Root, new SquadDocumentRequest(kind, "fact-checker"), Ct);

        Assert.Equal("inside", Assert.IsType<SquadDocumentResult.Found>(result).Content);
    }

    [Theory]
    [MemberData(nameof(AllKinds))]
    public async Task AMissingDocumentIsAbsent(SquadDocumentKind kind)
    {
        _tree.SquadDirectory();

        Assert.IsType<SquadDocumentResult.Absent>(await Read(kind));
    }

    /// <summary>AC (SEC-07): a <c>.squad</c> folder linked outside the root is refused for every document; the sentinel never appears.</summary>
    [Theory]
    [MemberData(nameof(AllKinds))]
    [Trait("Security", "SEC-07")]
    public async Task ASquadFolderLinkedOutsideTheRootIsRefused(SquadDocumentKind kind)
    {
        Directory.CreateSymbolicLink(_tree.SquadPath, _tree.Outside);

        AssertRefused(SquadDocumentRefusal.OutsideRoot, await Read(kind));
    }

    /// <summary>AC (SEC-07): a document linked to a file outside the root is refused; the sentinel never appears.</summary>
    [Theory]
    [MemberData(nameof(AllKinds))]
    [Trait("Security", "SEC-07")]
    public async Task ADocumentLinkedOutsideTheRootIsRefused(SquadDocumentKind kind)
    {
        WriteAllDocuments();
        var inside = Path.Combine(_tree.SquadPath, RelativePath(kind));
        File.Delete(inside);
        File.CreateSymbolicLink(inside, Path.Combine(_tree.Outside, RelativePath(kind)));

        AssertRefused(SquadDocumentRefusal.OutsideRoot, await Read(kind));
    }

    /// <summary>SEC-07: the <c>agents</c> folder, or one member's folder, linked outside the root is refused.</summary>
    [Theory]
    [InlineData(SquadDocumentKind.Charter, "agents")]
    [InlineData(SquadDocumentKind.History, "agents")]
    [InlineData(SquadDocumentKind.Charter, "member")]
    [InlineData(SquadDocumentKind.History, "member")]
    [Trait("Security", "SEC-07")]
    public async Task AMemberFolderLinkedOutsideTheRootIsRefused(SquadDocumentKind kind, string which)
    {
        var agents = Directory.CreateDirectory(Path.Combine(_tree.SquadDirectory(), "agents")).FullName;
        if (which == "agents")
        {
            Directory.Delete(agents);
            Directory.CreateSymbolicLink(agents, Path.Combine(_tree.Outside, "agents"));
        }
        else
        {
            Directory.CreateSymbolicLink(Path.Combine(agents, Member), Path.Combine(_tree.Outside, "member-folder"));
        }

        AssertRefused(SquadDocumentRefusal.OutsideRoot, await Read(kind));
    }

    /// <summary>
    /// AC (SEC-07): on Windows, a <c>.squad</c> directory junction outside the root is refused for
    /// every document. The junction is made with <c>mklink /J</c> in the test's own setup.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllKinds))]
    [Trait("Security", "SEC-07")]
    public async Task ASquadFolderJunctionOutsideTheRootIsRefusedOnWindows(SquadDocumentKind kind)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Directory junctions exist only on Windows.");
        SquadTree.CreateJunction(_tree.SquadPath, _tree.Outside);

        AssertRefused(SquadDocumentRefusal.OutsideRoot, await Read(kind));
    }

    /// <summary>SEC-07: on Windows, a member folder junction outside the root is refused.</summary>
    [Theory]
    [MemberData(nameof(MemberKinds))]
    [Trait("Security", "SEC-07")]
    public async Task AMemberFolderJunctionOutsideTheRootIsRefusedOnWindows(SquadDocumentKind kind)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Directory junctions exist only on Windows.");
        var agents = Directory.CreateDirectory(Path.Combine(_tree.SquadDirectory(), "agents")).FullName;
        SquadTree.CreateJunction(Path.Combine(agents, Member), Path.Combine(_tree.Outside, "member-folder"));

        AssertRefused(SquadDocumentRefusal.OutsideRoot, await Read(kind));
    }

    /// <summary>
    /// AC (SEC-07): the roster is built directly, bypassing SEC-11, with a member named
    /// <c>../../.ssh</c>. Under a root whose accepted folder is the squad directory, that member's
    /// documents would resolve to <c>.ssh</c> beside it, outside the root, where sentinel files
    /// wait. The request is refused for confinement and the sentinel never appears.
    /// </summary>
    [Theory]
    [MemberData(nameof(MemberKinds))]
    [Trait("Security", "SEC-07")]
    public async Task ARosterMemberNamedDotDotSshIsRefusedForConfinementAndTheSentinelNeverAppears(SquadDocumentKind kind)
    {
        const string id = "../../.ssh";
        var squad = _tree.SquadDirectory();
        Directory.CreateDirectory(Path.Combine(squad, "agents"));
        WriteMemberFiles(_tree.Project, ".ssh", SquadTree.Sentinel, flat: true);
        var root = new SquadRoot(_tree.Project, squad, squad, SquadRootSource.LinkedFollowed);
        var target = Path.GetFullPath(Path.Combine(squad, "agents", id, FileOf(kind)));
        Assert.True(File.Exists(target), "The sentinel must sit where the id resolves.");
        Assert.False(ConfinedFile.IsInside(target, root.AcceptedRoot), "The id must resolve outside the accepted root.");

        var result = await new SquadDocumentProvider(Roster(id)).ReadAsync(root, new SquadDocumentRequest(kind, id), Ct);

        var refused = AssertRefused(SquadDocumentRefusal.OutsideRoot, result);
        Assert.DoesNotContain(".ssh", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// SEC-07 (Bishop advisory A3): the same <c>../../.ssh</c> member under a normal project root.
    /// There the id would resolve to <c>&lt;project&gt;/.ssh</c>, which is inside the accepted root,
    /// so confinement alone would not stop it. The plain-segment guard refuses it before any path is
    /// built, so the refusal does not depend on the root and the sentinel never appears.
    /// </summary>
    [Theory]
    [MemberData(nameof(MemberKinds))]
    [Trait("Security", "SEC-07")]
    public async Task ARosterMemberNamedDotDotSshIsRefusedUnderTheProjectRootToo(SquadDocumentKind kind)
    {
        const string id = "../../.ssh";
        var squad = _tree.SquadDirectory();
        Directory.CreateDirectory(Path.Combine(squad, "agents"));
        WriteMemberFiles(_tree.Project, ".ssh", SquadTree.Sentinel, flat: true);
        var target = Path.GetFullPath(Path.Combine(squad, "agents", id, FileOf(kind)));
        Assert.True(File.Exists(target), "The sentinel must sit where the id resolves.");
        Assert.True(ConfinedFile.IsInside(target, _tree.Root.AcceptedRoot), "Under the project root the id resolves inside the accepted root.");

        var result = await new SquadDocumentProvider(Roster(id)).ReadAsync(_tree.Root, new SquadDocumentRequest(kind, id), Ct);

        var refused = AssertRefused(SquadDocumentRefusal.OutsideRoot, result);
        Assert.DoesNotContain(".ssh", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>SEC-07: any roster id that is not one plain path segment is refused for confinement, never read and never thrown on.</summary>
    [Theory]
    [MemberData(nameof(NonPlainIds))]
    [Trait("Security", "SEC-07")]
    public async Task ARosterIdThatIsNotAPlainNameIsRefusedForConfinement(string id)
    {
        WriteAllDocuments();

        foreach (var kind in new[] { SquadDocumentKind.Charter, SquadDocumentKind.History })
        {
            var result = await new SquadDocumentProvider(Roster(id)).ReadAsync(_tree.Root, new SquadDocumentRequest(kind, id), Ct);

            AssertRefused(SquadDocumentRefusal.OutsideRoot, result);
        }
    }

    public static TheoryData<string> UnlistedIds => ["lambert", "Parker", "PARKER", "parker ", "ghost"];

    /// <summary>
    /// AC: a member that is not on the roster is refused, even when its folder exists. Matching is
    /// exact: another case or a trailing space is a different member, and a listed member whose id
    /// failed SEC-11 (null) cannot be reached through its display name.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnlistedIds))]
    [Trait("Security", "SEC-06")]
    public async Task AMemberNotOnTheRosterIsRefused(string id)
    {
        WriteAllDocuments();
        WriteMemberFiles(_tree.SquadPath, "lambert", SquadTree.Sentinel);
        WriteMemberFiles(_tree.SquadPath, "ghost", SquadTree.Sentinel);
        var roster = new FakeRoster(new SquadRoster(
            RosterSource.TeamMd,
            [new SquadMember("Parker", null, null, [], Member), new SquadMember("ghost", null, null, [], null)],
            []));

        foreach (var kind in new[] { SquadDocumentKind.Charter, SquadDocumentKind.History })
        {
            var result = await new SquadDocumentProvider(roster).ReadAsync(_tree.Root, new SquadDocumentRequest(kind, id), Ct);

            var refused = AssertRefused(SquadDocumentRefusal.NotOnRoster, result);
            Assert.DoesNotContain(id.Trim(), refused.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>With no roster at all, no member's documents are read.</summary>
    [Theory]
    [MemberData(nameof(MemberKinds))]
    public async Task WithNoRosterEveryMemberIsRefused(SquadDocumentKind kind)
    {
        WriteAllDocuments();
        var roster = new FakeRoster(new SquadRoster(RosterSource.None, [], []));

        var result = await new SquadDocumentProvider(roster).ReadAsync(_tree.Root, new SquadDocumentRequest(kind, Member), Ct);

        AssertRefused(SquadDocumentRefusal.NotOnRoster, result);
    }

    /// <summary>AC (SEC-09): a document over 256 KiB is cut to the cap and flagged as truncated.</summary>
    [Theory]
    [MemberData(nameof(AllKinds))]
    [Trait("Security", "SEC-09")]
    public async Task AnOversizedDocumentIsTruncatedAndFlagged(SquadDocumentKind kind)
    {
        WriteAllDocuments();
        File.WriteAllText(Path.Combine(_tree.SquadPath, RelativePath(kind)), new string('x', ISquadDocumentProvider.MaxBytes + 100));

        var found = Assert.IsType<SquadDocumentResult.Found>(await Read(kind));

        Assert.True(found.Truncated);
        Assert.Equal(new string('x', ISquadDocumentProvider.MaxBytes), found.Content);
    }

    /// <summary>SEC-09: a document of exactly 256 KiB is whole and not flagged.</summary>
    [Fact]
    [Trait("Security", "SEC-09")]
    public async Task ADocumentAtTheCapIsWholeAndNotFlagged()
    {
        _tree.WriteSquadFile("decisions.md", new string('x', ISquadDocumentProvider.MaxBytes));

        var found = Assert.IsType<SquadDocumentResult.Found>(await Read(SquadDocumentKind.Decisions));

        Assert.False(found.Truncated);
        Assert.Equal(ISquadDocumentProvider.MaxBytes, found.Content.Length);
    }

    [Fact]
    public void TheCapIs256KiB() => Assert.Equal(262_144, ISquadDocumentProvider.MaxBytes);

    /// <summary>A UTF-8 byte order mark is not part of the text, and invalid UTF-8 becomes U+FFFD.</summary>
    [Fact]
    public async Task AByteOrderMarkIsSkippedAndInvalidUtf8IsReplaced()
    {
        File.WriteAllBytes(Path.Combine(_tree.SquadDirectory(), "team.md"), [0xEF, 0xBB, 0xBF, (byte)'#', 0xFF, (byte)'x']);

        var found = Assert.IsType<SquadDocumentResult.Found>(await Read(SquadDocumentKind.Team));

        Assert.Equal("#\uFFFDx", found.Content);
    }

    /// <summary>SEC-06: a team document named with a member is not a document on the list.</summary>
    [Theory]
    [MemberData(nameof(TeamKinds))]
    [Trait("Security", "SEC-06")]
    public async Task ATeamDocumentWithAMemberIsAnInvalidRequest(SquadDocumentKind kind)
    {
        WriteAllDocuments();

        AssertRefused(SquadDocumentRefusal.InvalidRequest, await Read(new SquadDocumentRequest(kind, Member)));
    }

    /// <summary>SEC-06: a charter or history with no member is not a document on the list.</summary>
    [Theory]
    [InlineData(SquadDocumentKind.Charter, null)]
    [InlineData(SquadDocumentKind.History, null)]
    [InlineData(SquadDocumentKind.Charter, "")]
    [InlineData(SquadDocumentKind.History, "")]
    [Trait("Security", "SEC-06")]
    public async Task AMemberDocumentWithoutAMemberIsAnInvalidRequest(SquadDocumentKind kind, string? id)
    {
        WriteAllDocuments();
        var roster = new FakeRoster(new SquadRoster(RosterSource.TeamMd, [new SquadMember("Empty", null, null, [], "")], []));

        var result = await new SquadDocumentProvider(roster).ReadAsync(_tree.Root, new SquadDocumentRequest(kind, id), Ct);

        AssertRefused(SquadDocumentRefusal.InvalidRequest, result);
    }

    /// <summary>SEC-06: a kind outside the fixed list is refused, not mapped to a file.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    [InlineData(99)]
    [Trait("Security", "SEC-06")]
    public async Task AKindOutsideTheListIsAnInvalidRequest(int kind)
    {
        WriteAllDocuments();

        AssertRefused(SquadDocumentRefusal.InvalidRequest, await Read(new SquadDocumentRequest((SquadDocumentKind)kind)));
    }

    /// <summary>SEC-07: a root whose squad directory is not under its accepted root reads nothing.</summary>
    [Theory]
    [MemberData(nameof(AllKinds))]
    [Trait("Security", "SEC-07")]
    public async Task ASquadDirectoryOutsideTheAcceptedRootIsRefused(SquadDocumentKind kind)
    {
        var root = new SquadRoot(_tree.Project, _tree.Project, _tree.Outside, SquadRootSource.ProjectLocal);

        var result = await new SquadDocumentProvider(Roster(Member)).ReadAsync(root, Request(kind), Ct);

        AssertRefused(SquadDocumentRefusal.OutsideRoot, result);
    }

    /// <summary>SEC-07: <c>.squad</c> swapped for a link outside the root between the check and the open is refused.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task AFolderSwappedForALinkDuringTheOpenIsRefused()
    {
        WriteAllDocuments();
        var swapped = false;

        SquadDocumentResult result;
        using (ConfinedFile.UseBeforeOpen(_ =>
        {
            Directory.Move(_tree.SquadPath, Path.Combine(_tree.Project, "moved-away"));
            Directory.CreateSymbolicLink(_tree.SquadPath, _tree.Outside);
            swapped = true;
        }))
        {
            result = await Read(SquadDocumentKind.Decisions);
        }

        Assert.True(swapped);
        AssertRefused(SquadDocumentRefusal.ChangedDuringOpen, result);
    }

    /// <summary>A folder with the document's name is not a regular file.</summary>
    [Theory]
    [MemberData(nameof(AllKinds))]
    [Trait("Security", "SEC-07")]
    public async Task AFolderWithTheDocumentNameIsRefused(SquadDocumentKind kind)
    {
        Directory.CreateDirectory(Path.Combine(_tree.SquadDirectory(), RelativePath(kind)));

        AssertRefused(SquadDocumentRefusal.NotRegularFile, await Read(kind));
    }

    /// <summary>A FIFO (on Windows a Unix domain socket file) named like a document is refused, not read and not waited on.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ASpecialFileDocumentIsRefusedWithoutHanging()
    {
        var path = Path.Combine(_tree.SquadDirectory(), "decisions.md");
        using var special = SquadTree.CreateSpecialFile(path);

        // Run on the thread pool: a blocking open then fails this test within the bound instead of hanging the run.
        var read = Task.Run(() => Read(SquadDocumentKind.Decisions), Ct);
        var finished = await Task.WhenAny(read, Task.Delay(HangBound, Ct)) == read;
        if (!finished)
        {
            // Opening the FIFO for writing releases a reader blocked in open(2).
            using (new FileStream(path, FileMode.Open, FileAccess.Write))
            {
            }

            await read.WaitAsync(HangBound, Ct);
        }

        Assert.True(finished, $"The read was still blocked on the special file after {HangBound}.");
        AssertRefused(SquadDocumentRefusal.NotRegularFile, await read);
    }

    /// <summary>A link loop cannot be resolved, so where the file is cannot be confirmed and it is not read.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ALinkLoopIsUnverifiable()
    {
        var squad = _tree.SquadDirectory();
        File.CreateSymbolicLink(Path.Combine(squad, "a"), Path.Combine(squad, "b"));
        File.CreateSymbolicLink(Path.Combine(squad, "b"), Path.Combine(squad, "a"));
        File.CreateSymbolicLink(Path.Combine(squad, "routing.md"), Path.Combine(squad, "a"));

        AssertRefused(SquadDocumentRefusal.Unverifiable, await Read(SquadDocumentKind.Routing));
    }

    /// <summary>
    /// A file that exists but cannot be opened or checked (libc lacks <c>fstat</c>) is refused as
    /// unreadable, and the provider returns rather than throws.
    /// </summary>
    [Fact]
    public async Task AFileThatCannotBeOpenedIsUnreadable()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows opens the file without native calls, so the seam is never reached.");
        WriteAllDocuments();

        SquadDocumentResult result;
        using (RegularFile.UseCalls(new FailingFStat()))
        {
            result = await Read(SquadDocumentKind.Team);
        }

        AssertRefused(SquadDocumentRefusal.Unreadable, result);
    }

    /// <summary>On Windows, a file another process holds open without sharing is refused as unreadable.</summary>
    [Fact]
    public async Task AFileHeldOpenWithoutSharingIsUnreadableOnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows enforces file sharing; macOS and Linux take no lock.");
        WriteAllDocuments();

        SquadDocumentResult result;
        using (new FileStream(Path.Combine(_tree.SquadPath, "team.md"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = await Read(SquadDocumentKind.Team);
        }

        AssertRefused(SquadDocumentRefusal.Unreadable, result);
    }

    [Fact]
    public async Task ACancelledReadThrows()
    {
        WriteAllDocuments();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new SquadDocumentProvider(Roster(Member)).ReadAsync(_tree.Root, Request(SquadDocumentKind.Team), cancelled.Token));
    }

    /// <summary>App-facing types are public, the providers are internal, and the backend-aware one (WB-054) comes from <c>AddWorkbenchCore</c>.</summary>
    [Fact]
    public void TheAppGetsThePublicContractFromAddWorkbenchCore()
    {
        Assert.True(typeof(ISquadDocumentProvider).IsPublic);
        Assert.True(typeof(SquadDocumentRequest).IsPublic);
        Assert.True(typeof(SquadDocumentResult).IsPublic);
        Assert.True(typeof(SquadDocumentKind).IsPublic);
        Assert.True(typeof(SquadDocumentStatus).IsPublic);
        Assert.True(typeof(SquadDocumentRefusal).IsPublic);
        Assert.False(typeof(SquadDocumentProvider).IsPublic);

        var services = new ServiceCollection();
        services.AddWorkbenchCore();
        using var provider = services.BuildServiceProvider();

        Assert.False(typeof(BackendAwareDocumentProvider).IsPublic);
        Assert.IsType<BackendAwareDocumentProvider>(provider.GetRequiredService<ISquadDocumentProvider>());
    }

    /// <summary>Decision 1d: every outcome names its status, including the two reserved for #54 and #55.</summary>
    [Fact]
    public void EveryOutcomeNamesItsStatus()
    {
        Assert.Equal(SquadDocumentStatus.Found, new SquadDocumentResult.Found("text", false).Status);
        Assert.Equal(SquadDocumentStatus.Absent, SquadDocumentResult.Absent.Instance.Status);
        Assert.Equal(SquadDocumentStatus.Refused, new SquadDocumentResult.Refused(SquadDocumentRefusal.NotOnRoster, "No.").Status);
        Assert.Equal(SquadDocumentStatus.StoredOnBackend, new SquadDocumentResult.StoredOnBackend("Orphan branch", "Kept on the backend.").Status);
        Assert.Equal(SquadDocumentStatus.LinkedTeam, new SquadDocumentResult.LinkedTeam("Linked team; the setting is off.").Status);
        Assert.Equal(5, Enum.GetValues<SquadDocumentStatus>().Length);
    }

    /// <summary>
    /// Decision 1d: the local provider returns only Found, Absent or Refused. Every kind is read in
    /// each state the tree can be in here (present, missing, linked outside, member off the roster),
    /// and none comes back as StoredOnBackend or LinkedTeam.
    /// </summary>
    [Fact]
    public async Task TheLocalProviderNeverReturnsTheBackendOrLinkedOutcomes()
    {
        var seen = new List<SquadDocumentStatus>();
        async Task ReadEveryKind(ISquadRosterReader roster)
        {
            foreach (var kind in Enum.GetValues<SquadDocumentKind>())
            {
                seen.Add((await new SquadDocumentProvider(roster).ReadAsync(_tree.Root, Request(kind), Ct)).Status);
            }
        }

        _tree.SquadDirectory();
        await ReadEveryKind(Roster(Member));
        await ReadEveryKind(Roster("someone-else"));
        WriteAllDocuments();
        await ReadEveryKind(Roster(Member));
        Directory.Delete(_tree.SquadPath, recursive: true);
        Directory.CreateSymbolicLink(_tree.SquadPath, _tree.Outside);
        await ReadEveryKind(Roster(Member));

        Assert.Contains(SquadDocumentStatus.Found, seen);
        Assert.Contains(SquadDocumentStatus.Absent, seen);
        Assert.Contains(SquadDocumentStatus.Refused, seen);
        Assert.All(seen, status => Assert.True(
            status is SquadDocumentStatus.Found or SquadDocumentStatus.Absent or SquadDocumentStatus.Refused,
            $"The local provider returned {status}."));
    }

    [Fact]
    public void TheRequestFactoriesNameTheDocument()
    {
        Assert.Equal(new SquadDocumentRequest(SquadDocumentKind.Routing, null), SquadDocumentRequest.For(SquadDocumentKind.Routing));
        Assert.Equal(new SquadDocumentRequest(SquadDocumentKind.Charter, Member), SquadDocumentRequest.CharterOf(Member));
        Assert.Equal(new SquadDocumentRequest(SquadDocumentKind.History, Member), SquadDocumentRequest.HistoryOf(Member));
    }

    private static string FileOf(SquadDocumentKind kind) => kind switch
    {
        SquadDocumentKind.Team => "team.md",
        SquadDocumentKind.Decisions => "decisions.md",
        SquadDocumentKind.Routing => "routing.md",
        SquadDocumentKind.Config => "config.json",
        SquadDocumentKind.Charter => "charter.md",
        SquadDocumentKind.History => "history.md",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static string RelativePath(SquadDocumentKind kind) =>
        kind is SquadDocumentKind.Charter or SquadDocumentKind.History ? Path.Combine("agents", Member, FileOf(kind)) : FileOf(kind);

    private static string InsideContent(SquadDocumentKind kind) => $"inside {kind}";

    private static SquadDocumentRequest Request(SquadDocumentKind kind) =>
        new(kind, kind is SquadDocumentKind.Charter or SquadDocumentKind.History ? Member : null);

    private static FakeRoster Roster(string id) =>
        new(new SquadRoster(RosterSource.TeamMd, [new SquadMember("Member", null, null, [], id)], []));

    /// <summary>Writes a member's charter and history under <c>&lt;folder&gt;/agents/&lt;id&gt;/</c>, or <c>&lt;folder&gt;/&lt;id&gt;/</c> when flat.</summary>
    private static void WriteMemberFiles(string folder, string id, string content, bool flat = false)
    {
        var member = Directory.CreateDirectory(flat ? Path.Combine(folder, id) : Path.Combine(folder, "agents", id)).FullName;
        File.WriteAllText(Path.Combine(member, "charter.md"), content);
        File.WriteAllText(Path.Combine(member, "history.md"), content);
    }

    /// <summary>The sentinel appears nowhere in the result, and nothing was read.</summary>
    private static SquadDocumentResult.Refused AssertRefused(SquadDocumentRefusal reason, SquadDocumentResult result)
    {
        var refused = Assert.IsType<SquadDocumentResult.Refused>(result);
        Assert.Equal(reason, refused.Reason);
        Assert.DoesNotContain(SquadTree.Sentinel, refused.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("inside", refused.Message, StringComparison.Ordinal);
        return refused;
    }

    private void WriteAllDocuments()
    {
        foreach (var kind in new[] { SquadDocumentKind.Team, SquadDocumentKind.Decisions, SquadDocumentKind.Routing, SquadDocumentKind.Config })
        {
            _tree.WriteSquadFile(FileOf(kind), InsideContent(kind));
        }

        var member = Directory.CreateDirectory(Path.Combine(_tree.SquadDirectory(), "agents", Member)).FullName;
        File.WriteAllText(Path.Combine(member, "charter.md"), InsideContent(SquadDocumentKind.Charter));
        File.WriteAllText(Path.Combine(member, "history.md"), InsideContent(SquadDocumentKind.History));
    }

    private Task<SquadDocumentResult> Read(SquadDocumentKind kind) => Read(Request(kind));

    private Task<SquadDocumentResult> Read(SquadDocumentRequest request) =>
        new SquadDocumentProvider(Roster(Member)).ReadAsync(_tree.Root, request, Ct);

    /// <summary>A roster reader that returns a roster built directly, bypassing SEC-11.</summary>
    private sealed class FakeRoster(SquadRoster roster) : ISquadRosterReader
    {
        public Task<SquadRoster> ReadAsync(SquadRoot root, CancellationToken ct) => Task.FromResult(roster);
    }

    /// <summary>libc, except that <c>fstat</c> fails to bind.</summary>
    private sealed class FailingFStat : RegularFile.IUnixCalls
    {
        public int Open(byte[] path, int flags) => RegularFile.LibcCalls.Instance.Open(path, flags);

        public int FStat(int fd, byte[] buffer, bool isMacOS) => throw new EntryPointNotFoundException("fstat");
    }
}
