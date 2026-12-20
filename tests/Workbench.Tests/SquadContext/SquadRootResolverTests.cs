using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Workbench.Core;
using Workbench.Core.Processes;
using Workbench.Core.Settings;
using Workbench.Core.SquadContext;
using Workbench.Tests.Health;
using Workbench.Tests.Settings;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// Linked and external Squad teams (WB-055, SEC-08, risk 9): a team outside the project is read only
/// when the user's own "Follow external Squad state" setting is on, and then only under the linked
/// root's confinement.
/// </summary>
[Trait("Security", "SEC-08")]
public sealed class SquadRootResolverTests : IDisposable
{
    private const string TeamMarker = "LINKED-TEAM-CONTENT-4e1b";

    private readonly string _base;

    /// <summary>A folder that is not under <see cref="_base"/>, for a home that is not below the team folder's parent.</summary>
    private readonly string _elsewhere;
    private readonly SettingsTestRoot _settings = new();

    public SquadRootResolverTests()
    {
        _base = RealPath.Resolve(Directory.CreateTempSubdirectory("wb055-").FullName);
        _elsewhere = RealPath.Resolve(Directory.CreateTempSubdirectory("wb055-elsewhere-").FullName);
        Project = Directory.CreateDirectory(Path.Combine(_base, "project")).FullName;
        Team = Directory.CreateDirectory(Path.Combine(_base, "team")).FullName;

        // The Squad 2.0.0 linked fixtures: the project points at ../team.
        CopyFixture("linked/project/.github/agents/squad.agent.md", Project, ".github", "agents", "squad.agent.md");
        CopyFixture("linked/project/.squad/config.json", Project, ".squad", "config.json");
        CopyFixture("linked/team/.squad/team.md", Team, ".squad", "team.md");
        CopyFixture("linked/team/.squad/config.json", Team, ".squad", "config.json");

        // Every team document holds the marker, so anything read from the team shows up.
        File.WriteAllText(Path.Combine(Team, ".squad", "decisions.md"), TeamMarker);
        File.WriteAllText(Path.Combine(Team, ".squad", "routing.md"), TeamMarker);
        var ripley = Directory.CreateDirectory(Path.Combine(Team, ".squad", "agents", "ripley")).FullName;
        File.WriteAllText(Path.Combine(ripley, "charter.md"), TeamMarker);
        File.WriteAllText(Path.Combine(ripley, "history.md"), TeamMarker);
    }

    public static TheoryData<SquadDocumentKind> AllKinds => [.. Enum.GetValues<SquadDocumentKind>()];

    /// <summary>Path segments that are not plain names. A ':' folder cannot exist on Windows.</summary>
    public static TheoryData<string> NonPlainSegments =>
        OperatingSystem.IsWindows() ? ["x\u0007y", "x\u001by"] : ["x\u0007y", "x\u001by", "a:b"];

    private string Project { get; }

    private string Team { get; }

    private SquadRoot LocalRoot => SquadRoot.ForLocalProject(ProjectInfo);

    private ProjectInfo ProjectInfo => new(Project, null, Core.Sessions.ProjectKind.Squad, Project);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _settings.Dispose();
        Directory.Delete(_base, recursive: true);
        Directory.Delete(_elsewhere, recursive: true);
    }

    /// <summary>
    /// AC 1: with the setting off (the user's store, through the product's composition root and the
    /// real health runner over the Squad 2.0.0 linked health fixture), every file the Squad tab's
    /// readers open is inside the project, and the team's content appears nowhere.
    /// </summary>
    [Fact]
    public async Task WithTheSettingOffNoFileOutsideTheProjectIsOpened()
    {
        using var provider = await Product(follow: false);
        var opened = new ConcurrentQueue<string>();
        using var hook = ConfinedFile.UseBeforeOpen(opened.Enqueue);

        var resolution = await provider.GetRequiredService<ISquadRootResolver>().ResolveAsync(ProjectInfo, Ct);
        var linked = AssertLinked(resolution, SquadRootResolver.SettingOffExplanation);
        Assert.Null(linked.Followed);

        var results = new List<object>();
        foreach (var kind in Enum.GetValues<SquadDocumentKind>())
        {
            var result = await provider.GetRequiredService<ISquadDocumentProvider>().ReadAsync(LocalRoot, Request(kind), Ct);
            Assert.Equal(SquadRootResolver.SettingOffExplanation, Assert.IsType<SquadDocumentResult.LinkedTeam>(result).Explanation);
            results.Add(result);
        }

        results.Add(await provider.GetRequiredService<ISquadRosterReader>().ReadAsync(LocalRoot, Ct));
        results.Add(await provider.GetRequiredService<ISquadConfigReader>().ReadAsync(LocalRoot, Ct));

        Assert.NotEmpty(opened);
        Assert.All(opened, path => Assert.True(ConfinedFile.IsInside(path, Project), $"Opened outside the project: {path}"));
        Assert.All(results, result => Assert.DoesNotContain(TeamMarker, Describe(result), StringComparison.Ordinal));
    }

    /// <summary>
    /// A guard beside AC 1, not its whole proof (Kane K1). The runtime test above records only opens
    /// made through <see cref="ConfinedFile"/>; this static scan narrows the other ways in (PO
    /// decision: PR #245 narrows its file-open scan claim).
    /// <para>
    /// What this test proves: starting from <see cref="SquadRootResolver"/> and
    /// <see cref="LinkedTeamDocumentProvider"/>, the scan reaches the Workbench.Core types named in a
    /// reached type's IL or signatures (generic arguments and element types included, closures and
    /// state machines walked with the type that wrote them), plus every Core type that implements a
    /// reached interface or derives from a reached abstract class. None of those types calls a
    /// file-open API (a <see cref="File"/> read, <see cref="FileStream"/>, <c>RegularFile</c>, a
    /// memory-mapped file, a <see cref="FileInfo"/> open, a path-taking reader or writer, or a
    /// platform call), except the 14 member edges pinned in <c>FileOpenReach.Pinned</c>, and the test
    /// asserts that exactly those were let through. <see cref="ConfinedFile"/>,
    /// <see cref="FileIdentity"/> and the health runner's team-root source are walked like any other
    /// type (Kane, #245 re-review (b)). Both start types take, and hold, only Core interfaces, and no
    /// Core type outside the walk calls a reached constructor, method or field whose declared
    /// parameter or field type contains a delegate type (Kane (a)).
    /// </para>
    /// <para>
    /// Accepted residual gap (what the scan does not see). Given to a reached type other than the
    /// start types, whose inputs are not pinned: N1, a delegate wrapped in a non-delegate generic such
    /// as <c>Lazy&lt;T&gt;</c>; N3, a delegate passed as <c>object</c> and cast back; N5, a delegate
    /// resolved from an <c>IServiceProvider</c>. N2, a Core subclass of a reached non-sealed,
    /// non-abstract Core class, built outside the walk (only interfaces and abstract classes are
    /// followed to their implementations). P1, a pinned caller member's own body misusing its allowed
    /// call (a pin names the caller and target members, not the arguments or the order of checks);
    /// the behavior tests on <see cref="ConfinedFile"/> and the readers cover that. Reflection and
    /// types outside Workbench.Core given in through DI are not seen either.
    /// </para>
    /// </summary>
    [Fact]
    public void NoReachedCoreTypeOpensAFileExceptThroughThePinnedEdges()
    {
        var (reached, violations, exempted) = Architecture.FileOpenReach.From(typeof(SquadRootResolver), typeof(LinkedTeamDocumentProvider));

        // The walk is live: it crosses interfaces to their implementations, and walks the types that hold a pinned edge.
        Assert.Contains(typeof(SquadConfigReader), reached);
        Assert.Contains(typeof(SquadDocumentProvider), reached);
        Assert.Contains(typeof(ConfinedFile), reached);
        Assert.Contains(typeof(FileIdentity), reached);
        Assert.Contains(typeof(FileIdentity).GetNestedType("Unix", System.Reflection.BindingFlags.NonPublic)!, reached);
        Assert.Contains(typeof(FileIdentity).GetNestedType("Windows", System.Reflection.BindingFlags.NonPublic)!, reached);
        Assert.Contains(typeof(UserSquadFollowSetting), reached);
        Assert.Contains(Architecture.FileOpenReach.TeamRootSource, reached);
        Assert.DoesNotContain(typeof(Core.Health.SquadHealthRunner), reached);
        Assert.Empty(violations);

        // Exactly the pinned edges were let through, and each of them is used.
        Assert.Equal(Architecture.FileOpenReach.Pinned.Order(StringComparer.Ordinal), exempted.Order(StringComparer.Ordinal));
    }

    /// <summary>The walk itself flags a direct open: <see cref="ProjectFile"/> opens through <c>RegularFile</c>, not <see cref="ConfinedFile"/>.</summary>
    [Fact]
    public void TheFileOpenWalkFlagsADirectOpen()
    {
        Assert.Contains(
            "Workbench.Core.SquadContext.ProjectFile.ReadAsync -> Workbench.Core.IO.RegularFile.OpenForRead",
            Architecture.FileOpenReach.From(typeof(ProjectFile)).Violations);
    }

    /// <summary>AC 2: with the setting on, the linked team's roster and documents appear, read under the linked root.</summary>
    [Fact]
    public async Task WithTheSettingOnTheLinkedRosterAndDocumentsAppear()
    {
        using var provider = await Product(follow: true);

        var linked = AssertLinked(await provider.GetRequiredService<ISquadRootResolver>().ResolveAsync(ProjectInfo, Ct), SquadRootResolver.FollowedExplanation);
        var followed = Assert.IsType<SquadRoot>(linked.Followed);
        Assert.Equal(SquadRootSource.LinkedFollowed, followed.Source);
        Assert.True(RealPath.AreSame(Team, followed.AcceptedRoot));

        var roster = await provider.GetRequiredService<ISquadRosterReader>().ReadAsync(followed, Ct);
        Assert.Contains(roster.Members, member => member.Id == "ripley");
        Assert.Contains(roster.Members, member => member.Id == "kane");

        var documents = provider.GetRequiredService<ISquadDocumentProvider>();
        Assert.Contains("Ripley", Assert.IsType<SquadDocumentResult.Found>(await documents.ReadAsync(followed, Request(SquadDocumentKind.Team), Ct)).Content, StringComparison.Ordinal);
        Assert.Equal(TeamMarker, Assert.IsType<SquadDocumentResult.Found>(await documents.ReadAsync(followed, Request(SquadDocumentKind.Decisions), Ct)).Content);
        Assert.Equal(TeamMarker, Assert.IsType<SquadDocumentResult.Found>(await documents.ReadAsync(followed, SquadDocumentRequest.CharterOf("ripley"), Ct)).Content);
    }

    /// <summary>AC 3: the explanation names the setting to change, and never the linked path.</summary>
    [Fact]
    public async Task TheExplanationTellsTheUserWhichSettingToChange()
    {
        var linked = AssertLinked(await Create(follow: false).ResolveAsync(ProjectInfo, Ct), SquadRootResolver.SettingOffExplanation);

        Assert.Contains("turn on the \"Follow external Squad state\" setting", linked.Explanation, StringComparison.Ordinal);
        Assert.Equal("Follow external Squad state", SquadRootResolver.SettingName);
    }

    /// <summary>Task 4: nothing in the repository turns the setting on; only the user's store is read.</summary>
    [Fact]
    public async Task NoFileInTheRepositoryCanTurnTheSettingOn()
    {
        File.WriteAllText(
            Path.Combine(Project, ".squad", "config.json"),
            """{ "teamRoot": "../team", "followExternalSquadState": true, "FollowExternalSquadState": true }""");
        using var provider = await Product(follow: false);

        var linked = AssertLinked(await provider.GetRequiredService<ISquadRootResolver>().ResolveAsync(ProjectInfo, Ct), SquadRootResolver.SettingOffExplanation);

        Assert.Null(linked.Followed);
    }

    /// <summary>Fail closed: a setting that cannot be read counts as off.</summary>
    [Fact]
    public async Task ASettingThatCannotBeReadCountsAsOff()
    {
        var resolver = Resolver(Hints(Team), new SquadConfigReader(), () => throw new InvalidOperationException("store broken"), null);

        Assert.Null(AssertLinked(await resolver.ResolveAsync(ProjectInfo, Ct), SquadRootResolver.SettingOffExplanation).Followed);
    }

    /// <summary>Squad resolving the team to the project itself is a local team.</summary>
    [Fact]
    public async Task ATeamSquadResolvesInsideTheProjectIsLocal()
    {
        var resolution = await Create(follow: false, Hints(Project)).ResolveAsync(ProjectInfo, Ct);

        Assert.True(RealPath.AreSame(Project, Assert.IsType<SquadRootResolution.Local>(resolution).Root.AcceptedRoot));
    }

    /// <summary>Without Squad and without <c>teamRoot</c>, the project's own <c>.squad/</c> is used (spec 2.14 fallback).</summary>
    [Fact]
    public async Task WithoutSquadAndWithoutATeamRootTheTeamIsLocal()
    {
        File.WriteAllText(Path.Combine(Project, ".squad", "config.json"), """{ "version": 1 }""");

        Assert.IsType<SquadRootResolution.Local>(await Create(follow: true, NoHints()).ResolveAsync(ProjectInfo, Ct));
    }

    /// <summary>
    /// Without Squad, a <c>teamRoot</c> still marks the team as linked, and its path is never
    /// resolved here: nothing outside the project is opened, whatever the setting.
    /// </summary>
    [Theory]
    [InlineData(false, SquadRootResolver.SettingOffExplanation)]
    [InlineData(true, SquadRootResolver.NoSquadExplanation)]
    public async Task WithoutSquadAConfigTeamRootIsLinkedAndNotFollowed(bool follow, string explanation)
    {
        var opened = new ConcurrentQueue<string>();
        using var hook = ConfinedFile.UseBeforeOpen(opened.Enqueue);

        var linked = AssertLinked(await Create(follow, NoHints()).ResolveAsync(ProjectInfo, Ct), explanation);

        Assert.Null(linked.Followed);
        Assert.All(opened, path => Assert.True(ConfinedFile.IsInside(path, Project), $"Opened outside the project: {path}"));
    }

    /// <summary>Risk 9: even with the setting on, the disk root is never followed.</summary>
    [Fact]
    public async Task AFileSystemRootIsNeverFollowed()
    {
        var root = Path.GetPathRoot(Team)!;

        var linked = AssertLinked(await Create(follow: true, Hints(root, Path.Combine(root, ".squad"))).ResolveAsync(ProjectInfo, Ct), SquadRootResolver.TooBroadExplanation);

        Assert.Null(linked.Followed);
    }

    /// <summary>Risk 9: the user's home, and any folder above it, is never followed.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("below")]
    public async Task TheHomeFolderOrAnAncestorIsNeverFollowed(string belowTeam)
    {
        var home = Directory.CreateDirectory(Path.Combine(Team, belowTeam)).FullName;
        var resolver = Resolver(Hints(Team), new SquadConfigReader(), () => true, home);

        Assert.Null(AssertLinked(await resolver.ResolveAsync(ProjectInfo, Ct), SquadRootResolver.TooBroadExplanation).Followed);
    }

    /// <summary>
    /// Bishop R1, risk 9 on macOS: the Data-volume firmlink spellings of home, of the folder above
    /// it and of the data volume root name the same folders as <c>/Users/...</c>, <c>/Users</c> and a
    /// volume root. They are refused by file identity, not followed. Runs on every macOS host.
    /// </summary>
    [Theory]
    [InlineData("/System/Volumes/Data/Users")]
    [InlineData("/System/Volumes/Data")]
    [InlineData("<data-volume-home>")]
    public async Task AMacFirmlinkSpellingOfHomeOrAnAncestorIsNeverFollowed(string hint)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Firmlinks exist only on macOS 10.15 and later.");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var teamRoot = hint == "<data-volume-home>" ? "/System/Volumes/Data" + home : hint;
        Assert.True(Directory.Exists(teamRoot), $"Expected the firmlink spelling {teamRoot} to exist.");
        var resolver = Resolver(Hints(teamRoot), new SquadConfigReader(), () => true, home);

        Assert.Null(AssertLinked(await resolver.ResolveAsync(ProjectInfo, Ct), SquadRootResolver.TooBroadExplanation).Followed);
    }

    /// <summary>
    /// Bishop R1 on Windows: the <c>\\?\</c> spelling of the folder above home, and the same folder
    /// with a trailing dot, which Win32 drops, are refused by file identity.
    /// </summary>
    [Theory]
    [InlineData(@"\\?\")]
    [InlineData(".")]
    public async Task AWindowsSpellingOfTheFolderAboveHomeIsNeverFollowed(string form)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows path forms.");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var above = Path.GetDirectoryName(home)!;
        var teamRoot = form == "." ? above + "." : form + above;
        var resolver = Resolver(Hints(teamRoot), new SquadConfigReader(), () => true, home);

        Assert.Null(AssertLinked(await resolver.ResolveAsync(ProjectInfo, Ct), SquadRootResolver.TooBroadExplanation).Followed);
    }

    /// <summary>
    /// Risk 9 by identity on every system: a team folder whose identity is that of home's parent
    /// (another spelling of it) is refused, and so is one whose parent is on another volume (a
    /// volume root). The identities are given by the test, so the comparison itself is pinned.
    /// </summary>
    [Theory]
    [InlineData("same-as-home-parent")]
    [InlineData("same-as-home")]
    [InlineData("volume-root")]
    public async Task ATeamFolderWithTheIdentityOfHomeAnAncestorOrAVolumeRootIsRefused(string shape)
    {
        var home = Directory.CreateDirectory(Path.Combine(_base, "home", "me")).FullName;
        var target = shape switch
        {
            "same-as-home" => home,
            "same-as-home-parent" => Path.GetDirectoryName(home)!,
            _ => null,
        };

        FileIdentity? IdentityOf(string path)
        {
            var real = FileIdentity.Of(path);
            if (target is not null && RealPath.AreSame(path, Team))
            {
                return FileIdentity.Of(target);
            }

            if (target is null && RealPath.AreSame(path, _base))
            {
                return real is { } id ? id with { Volume = id.Volume + 1 } : null;
            }

            return real;
        }

        var resolver = Resolver(Hints(Team), new SquadConfigReader(), () => true, home, IdentityOf);

        Assert.Null(AssertLinked(await resolver.ResolveAsync(ProjectInfo, Ct), SquadRootResolver.TooBroadExplanation).Followed);
    }

    /// <summary>
    /// Fail closed: when the identity of the team folder, or of home or a folder above home, cannot
    /// be read, the team is refused as too broad. The parent's case is
    /// <see cref="AParentIdentityThatCannotBeReadCountsAsTooBroad"/>.
    /// </summary>
    [Theory]
    [InlineData("team")]
    [InlineData("home")]
    [InlineData("above-home")]
    public async Task AnIdentityThatCannotBeReadCountsAsTooBroad(string unreadable)
    {
        var home = Directory.CreateDirectory(Path.Combine(_base, "home", "me")).FullName;
        var blind = unreadable switch
        {
            "team" => Team,
            "home" => home,
            _ => Path.GetDirectoryName(home)!,
        };
        var resolver = Resolver(
            Hints(Team), new SquadConfigReader(), () => true, home, path => RealPath.AreSame(path, blind) ? null : FileIdentity.Of(path));

        Assert.Null(AssertLinked(await resolver.ResolveAsync(ProjectInfo, Ct), SquadRootResolver.TooBroadExplanation).Followed);
    }

    /// <summary>The identity check does not refuse an ordinary team folder: with real identities and a real home elsewhere, it is followed.</summary>
    [Fact]
    public async Task AnOrdinaryTeamFolderIsStillFollowedWithTheIdentityCheck()
    {
        var home = Directory.CreateDirectory(Path.Combine(_base, "home", "me")).FullName;
        var resolver = Resolver(Hints(Team), new SquadConfigReader(), () => true, home);

        Assert.NotNull(AssertLinked(await resolver.ResolveAsync(ProjectInfo, Ct), SquadRootResolver.FollowedExplanation).Followed);
    }

    /// <summary>
    /// Bishop R2: when the identity of the team folder's parent cannot be read, the team is refused as
    /// too broad. Home is in a folder of its own, not below the team's parent, so the home check
    /// cannot decide first.
    /// </summary>
    [Fact]
    public async Task AParentIdentityThatCannotBeReadCountsAsTooBroad()
    {
        var home = Directory.CreateDirectory(Path.Combine(_elsewhere, "home", "me")).FullName;
        var resolver = Resolver(Hints(Team), new SquadConfigReader(), () => true, home, path => RealPath.AreSame(path, _base) ? null : FileIdentity.Of(path));

        Assert.Null(AssertLinked(await resolver.ResolveAsync(ProjectInfo, Ct), SquadRootResolver.TooBroadExplanation).Followed);
    }

    /// <summary>
    /// Bishop R2: a team folder whose parent has its identity (on Linux, a bind mount of the team
    /// folder onto a folder below it) is refused as too broad. Home is not below the team's parent,
    /// and the volume is the same, so only the comparison with the parent decides.
    /// </summary>
    [Fact]
    public async Task ATeamFolderWithTheIdentityOfItsParentIsRefused()
    {
        var home = Directory.CreateDirectory(Path.Combine(_elsewhere, "home", "me")).FullName;
        var resolver = Resolver(Hints(Team), new SquadConfigReader(), () => true, home, path => FileIdentity.Of(RealPath.AreSame(path, _base) ? Team : path));

        Assert.Null(AssertLinked(await resolver.ResolveAsync(ProjectInfo, Ct), SquadRootResolver.TooBroadExplanation).Followed);
    }

    /// <summary>Bishop R2: the real <see cref="FileIdentity.Of"/> gives null, never an identity, for a path that does not exist (stat fails; on Windows, the open fails).</summary>
    [Fact]
    public void TheRealIdentityOfAMissingPathIsNull()
    {
        Assert.NotNull(FileIdentity.Of(Team));
        Assert.Null(FileIdentity.Of(Path.Combine(_base, "missing", "team")));
    }

    /// <summary>Bishop R2 on Unix: the real <see cref="FileIdentity.Of"/> gives null for a folder it may not look into (stat fails with EACCES).</summary>
    [Fact]
    public void TheRealIdentityOfAFolderThatCannotBeSearchedIsNull()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions.");
        var locked = Directory.CreateDirectory(Path.Combine(_base, "locked")).FullName;
        var inside = Directory.CreateDirectory(Path.Combine(locked, "team")).FullName;
        Assert.NotNull(FileIdentity.Of(inside));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(locked, UnixFileMode.None);
            try
            {
                Assert.Null(FileIdentity.Of(inside));
            }
            finally
            {
                File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
    }

    /// <summary>
    /// Bishop R1 (#245 re-review), risk 9 at every read: the followed team folder is swapped for a
    /// link to home after it was resolved. The root the caller holds then reads nothing from home:
    /// documents give <c>LinkedTeam</c>, and the roster, the config and <see cref="ConfinedFile"/>
    /// itself refuse the root, because it no longer resolves to the folder that was checked.
    /// </summary>
    [Fact]
    public async Task AFollowedFolderSwappedForALinkToHomeAfterResolutionIsNotRead()
    {
        var home = HomeWithSecrets();
        var resolver = Resolver(Hints(Team), new SquadConfigReader(), () => true, home);
        var followed = Assert.IsType<SquadRoot>(AssertLinked(await resolver.ResolveAsync(ProjectInfo, Ct), SquadRootResolver.FollowedExplanation).Followed);
        var documents = new LinkedTeamDocumentProvider(new SquadDocumentProvider(new SquadRosterReader()), resolver);
        Assert.Equal(TeamMarker, Assert.IsType<SquadDocumentResult.Found>(await documents.ReadAsync(followed, Request(SquadDocumentKind.Decisions), Ct)).Content);

        Directory.Move(Team, Team + "-gone");
        Directory.CreateSymbolicLink(Team, home);

        var bound = TimeSpan.FromSeconds(10);
        foreach (var kind in Enum.GetValues<SquadDocumentKind>())
        {
            var result = await documents.ReadAsync(followed, Request(kind), Ct).WaitAsync(bound, Ct);
            Assert.Equal(SquadRootResolver.ChangedExplanation, Assert.IsType<SquadDocumentResult.LinkedTeam>(result).Explanation);
        }

        var roster = await new SquadRosterReader().ReadAsync(followed, Ct).WaitAsync(bound, Ct);
        Assert.Empty(roster.Members);
        Assert.DoesNotContain(HomeSecret, Describe(roster), StringComparison.Ordinal);

        var config = await new SquadConfigReader().ReadAsync(followed, Ct).WaitAsync(bound, Ct);
        Assert.Equal(ConfigStatus.Refused, config.Status);
        Assert.DoesNotContain(HomeSecret, Describe(config), StringComparison.Ordinal);

        var raw = await ConfinedFile.ReadAsync(followed.AcceptedRoot, [".squad", "decisions.md"], 1024, Ct).WaitAsync(bound, Ct);
        Assert.Equal(ConfinementReason.ChangedDuringOpen, Assert.IsType<ConfinedRead.Refused>(raw).Reason);
    }

    /// <summary>
    /// Risk 9 at every read: the followed team folder is replaced by another folder at the same
    /// path after it was resolved. The path still resolves to itself, so only the pinned identity
    /// shows the change, and the documents give <c>LinkedTeam</c>.
    /// </summary>
    [Fact]
    public async Task AFollowedFolderReplacedByAnotherFolderAfterResolutionIsNotRead()
    {
        var followed = await FollowedRoot(Resolver(Hints(Team), new SquadConfigReader(), () => true, null));
        Directory.Move(Team, Team + "-gone");
        Directory.CreateDirectory(Path.Combine(Team, ".squad"));
        File.WriteAllText(Path.Combine(Team, ".squad", "decisions.md"), "REPLACED");

        var result = await followed.Documents.ReadAsync(followed.Root, Request(SquadDocumentKind.Decisions), Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.Equal(SquadRootResolver.ChangedExplanation, Assert.IsType<SquadDocumentResult.LinkedTeam>(result).Explanation);
    }

    /// <summary>
    /// Risk 9 at every read: a followed folder that now fails the too-broad check (here, home's
    /// identity can no longer be read) is not read, though its path and identity are unchanged.
    /// </summary>
    [Fact]
    public async Task AFollowedFolderThatIsNowTooBroadIsNotRead()
    {
        var home = Directory.CreateDirectory(Path.Combine(_elsewhere, "home", "me")).FullName;
        var blind = false;
        var followed = await FollowedRoot(Resolver(Hints(Team), new SquadConfigReader(), () => true, home, path => blind && RealPath.AreSame(path, home) ? null : FileIdentity.Of(path)));
        blind = true;

        var result = await followed.Documents.ReadAsync(followed.Root, Request(SquadDocumentKind.Decisions), Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.Equal(SquadRootResolver.ChangedExplanation, Assert.IsType<SquadDocumentResult.LinkedTeam>(result).Explanation);
    }

    /// <summary>A followed root the resolver did not hand out (it carries no checked identity) is not read, even for an ordinary folder.</summary>
    [Fact]
    public async Task AFollowedRootTheResolverDidNotHandOutIsNotRead()
    {
        var resolver = Resolver(Hints(Team), new SquadConfigReader(), () => true, null);
        var made = new SquadRoot(Team, Team, Path.Combine(Team, ".squad"), SquadRootSource.LinkedFollowed);

        var result = await new LinkedTeamDocumentProvider(new SquadDocumentProvider(new SquadRosterReader()), resolver)
            .ReadAsync(made, Request(SquadDocumentKind.Decisions), Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.Equal(SquadRootResolver.ChangedExplanation, Assert.IsType<SquadDocumentResult.LinkedTeam>(result).Explanation);
    }

    /// <summary>A followed root that has not changed is read at every read, not only the first.</summary>
    [Fact]
    public async Task AnUnchangedFollowedRootIsReadEveryTime()
    {
        var followed = await FollowedRoot(Resolver(Hints(Team), new SquadConfigReader(), () => true, null));

        for (var i = 0; i < 2; i++)
        {
            var result = await followed.Documents.ReadAsync(followed.Root, Request(SquadDocumentKind.Decisions), Ct);
            Assert.Equal(TeamMarker, Assert.IsType<SquadDocumentResult.Found>(result).Content);
        }
    }

    /// <summary>A linked team folder that does not exist is refused.</summary>
    [Fact]
    public async Task AMissingLinkedFolderIsRefused()
    {
        var missing = Path.Combine(_base, "missing");

        Assert.Null(AssertLinked(await Create(follow: true, Hints(missing)).ResolveAsync(ProjectInfo, Ct), SquadRootResolver.UnusableExplanation).Followed);
    }

    /// <summary>A hint that is not an absolute path is refused, never resolved against the current directory.</summary>
    [Theory]
    [InlineData(true, SquadRootResolver.UnusableExplanation)]
    [InlineData(false, SquadRootResolver.SettingOffExplanation)]
    public async Task ARelativeHintIsRefused(bool follow, string explanation)
    {
        var source = new FakeTeamRootSource(_ => Task.FromResult<(string?, string?)>(("../team", "../team/.squad")));

        Assert.Null(AssertLinked(await Create(follow, source).ResolveAsync(ProjectInfo, Ct), explanation).Followed);
    }

    /// <summary>A squad directory that is not below the linked team root is refused.</summary>
    [Fact]
    public async Task ASquadDirectoryOutsideTheTeamRootIsRefused()
    {
        var elsewhere = Directory.CreateDirectory(Path.Combine(_base, "elsewhere", ".squad")).FullName;

        Assert.Null(AssertLinked(await Create(follow: true, Hints(Team, elsewhere)).ResolveAsync(ProjectInfo, Ct), SquadRootResolver.UnusableExplanation).Followed);
    }

    /// <summary>
    /// #234 advisory A2 at the resolver: a folder between the linked root and its squad directory
    /// whose name is not plain (a colon or control character) is refused, not thrown.
    /// </summary>
    [Theory]
    [MemberData(nameof(NonPlainSegments))]
    public async Task ANonPlainFolderToTheLinkedSquadDirectoryIsRefusedNotThrown(string segment)
    {
        var squad = Path.Combine(Team, segment, ".squad");
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(squad);
        }

        Assert.Null(AssertLinked(await Create(follow: true, Hints(Team, squad)).ResolveAsync(ProjectInfo, Ct), SquadRootResolver.UnusableExplanation).Followed);
    }

    /// <summary>
    /// #234 advisory A2 in the readers: a root whose path from the accepted root to the squad
    /// directory holds a colon or control character gives a refusal, not an
    /// <see cref="ArgumentException"/>, from the document provider, and an ordinary refused result
    /// from the config and roster readers.
    /// </summary>
    [Theory]
    [MemberData(nameof(NonPlainSegments))]
    public async Task ANonPlainSegmentToTheSquadDirectoryIsRefusedNotThrown(string segment)
    {
        var root = new SquadRoot(Team, Team, Path.Combine(Team, segment, ".squad"), SquadRootSource.LinkedFollowed);

        foreach (var kind in Enum.GetValues<SquadDocumentKind>())
        {
            var result = await new SquadDocumentProvider(new SquadRosterReader()).ReadAsync(root, Request(kind), Ct);
            Assert.True(
                result is SquadDocumentResult.Refused { Reason: SquadDocumentRefusal.OutsideRoot } or SquadDocumentResult.Refused { Reason: SquadDocumentRefusal.NotOnRoster },
                $"{kind}: {result}");
        }

        Assert.Equal(ConfigStatus.Refused, (await new SquadConfigReader().ReadAsync(root, Ct)).Status);
        Assert.DoesNotContain(TeamMarker, Describe(await new SquadRosterReader().ReadAsync(root, Ct)), StringComparison.Ordinal);
    }

    /// <summary>The health runner shut down under the call: Squad is unavailable, so the config's <c>teamRoot</c> decides.</summary>
    [Fact]
    public async Task AHealthRunnerShutDownMidCallFallsBackToTheConfig()
    {
        var source = new FakeTeamRootSource(_ => throw new OperationCanceledException("The runner was disposed."));

        AssertLinked(await Create(follow: true, source).ResolveAsync(ProjectInfo, Ct), SquadRootResolver.NoSquadExplanation);
    }

    /// <summary>The health runner was already disposed: as above.</summary>
    [Fact]
    public async Task ADisposedHealthRunnerFallsBackToTheConfig()
    {
        var source = new FakeTeamRootSource(_ => throw new ObjectDisposedException("SquadHealthRunner"));

        AssertLinked(await Create(follow: true, source).ResolveAsync(ProjectInfo, Ct), SquadRootResolver.NoSquadExplanation);
    }

    /// <summary>
    /// The caller's own cancellation ends the call and is not taken for an unavailable Squad: the
    /// config is not consulted (the fake config reader ignores cancellation, so only the catch filter stops it).
    /// </summary>
    [Fact]
    public async Task TheCallersCancellationIsNotSwallowed()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var source = new FakeTeamRootSource(token =>
        {
            cancel.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult<(string?, string?)>((null, null));
        });

        var config = new FakeConfigReader();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Resolver(source, config, () => true, null).ResolveAsync(LocalRoot, cancel.Token));
        Assert.Equal(0, config.Calls);
    }

    /// <summary>The decorator: a project-local root of a linked team gives <c>LinkedTeam</c>, and the inner provider is never called.</summary>
    [Theory]
    [MemberData(nameof(AllKinds))]
    public async Task ALocalRootOfALinkedTeamGivesLinkedTeamWithoutReading(SquadDocumentKind kind)
    {
        var inner = new CountingProvider(new SquadDocumentProvider(new SquadRosterReader()));

        var result = await new LinkedTeamDocumentProvider(inner, Create(follow: false)).ReadAsync(LocalRoot, Request(kind), Ct);

        Assert.Equal(SquadRootResolver.SettingOffExplanation, Assert.IsType<SquadDocumentResult.LinkedTeam>(result).Explanation);
        Assert.Equal(0, inner.Calls);
    }

    /// <summary>
    /// A request malformed by its shape alone (a team document with a member, a charter or history
    /// without one, or a member id that is not a plain name, as in a traversal) is refused by #53 as
    /// before, and Squad is not asked where the team is (#244: such a request starts no health run).
    /// </summary>
    [Theory]
    [InlineData(SquadDocumentKind.Decisions, "ripley", SquadDocumentRefusal.InvalidRequest)]
    [InlineData(SquadDocumentKind.Charter, null, SquadDocumentRefusal.InvalidRequest)]
    [InlineData(SquadDocumentKind.History, "../../.ssh", SquadDocumentRefusal.NotOnRoster)]
    [InlineData((SquadDocumentKind)99, null, SquadDocumentRefusal.InvalidRequest)]
    public async Task AMalformedRequestIsRefusedWithoutAskingSquadWhereTheTeamIs(SquadDocumentKind kind, string? memberId, SquadDocumentRefusal reason)
    {
        var asked = 0;
        var source = new FakeTeamRootSource(_ =>
        {
            Interlocked.Increment(ref asked);
            return Task.FromResult<(string?, string?)>((Team, Path.Combine(Team, ".squad")));
        });

        var result = await new LinkedTeamDocumentProvider(new SquadDocumentProvider(new SquadRosterReader()), Create(follow: false, source))
            .ReadAsync(LocalRoot, new SquadDocumentRequest(kind, memberId), Ct);

        Assert.Equal(reason, Assert.IsType<SquadDocumentResult.Refused>(result).Reason);
        Assert.Equal(0, Volatile.Read(ref asked));
    }

    /// <summary>With the setting on, a project-local root still reads nothing outside; the documents come through the followed root.</summary>
    [Fact]
    public async Task WithTheSettingOnALocalRootStillGivesLinkedTeam()
    {
        var result = await new LinkedTeamDocumentProvider(new SquadDocumentProvider(new SquadRosterReader()), Create(follow: true))
            .ReadAsync(LocalRoot, Request(SquadDocumentKind.Decisions), Ct);

        Assert.Equal(SquadRootResolver.FollowedExplanation, Assert.IsType<SquadDocumentResult.LinkedTeam>(result).Explanation);
    }

    /// <summary>The decorator passes a local team's documents through unchanged.</summary>
    [Fact]
    public async Task ALocalTeamsDocumentsAreReadAsBefore()
    {
        File.WriteAllText(Path.Combine(Project, ".squad", "decisions.md"), "inside decisions");

        var result = await new LinkedTeamDocumentProvider(new SquadDocumentProvider(new SquadRosterReader()), Create(follow: false, Hints(Project)))
            .ReadAsync(LocalRoot, Request(SquadDocumentKind.Decisions), Ct);

        Assert.Equal("inside decisions", Assert.IsType<SquadDocumentResult.Found>(result).Content);
    }

    /// <summary>The resolver is public by interface, internal by implementation, and comes from <c>AddWorkbenchCore</c>.</summary>
    [Fact]
    public void TheAppGetsTheResolverFromAddWorkbenchCore()
    {
        Assert.True(typeof(ISquadRootResolver).IsPublic);
        Assert.True(typeof(SquadRootResolution).IsPublic);
        Assert.False(typeof(SquadRootResolver).IsPublic);
        Assert.False(typeof(LinkedTeamDocumentProvider).IsPublic);

        using var provider = new ServiceCollection().AddWorkbenchCore().BuildServiceProvider();

        Assert.IsType<SquadRootResolver>(provider.GetRequiredService<ISquadRootResolver>());
        var documents = Assert.IsType<LinkedTeamDocumentProvider>(provider.GetRequiredService<ISquadDocumentProvider>());
        Assert.IsType<BackendAwareDocumentProvider>(documents.Inner);
    }

    private const string HomeSecret = "HOME-SECRET-91c2";

    /// <summary>A home folder, in a folder of its own, whose <c>.squad/</c> holds secrets in every file a reader opens.</summary>
    private string HomeWithSecrets()
    {
        var home = Directory.CreateDirectory(Path.Combine(_elsewhere, "home", "me")).FullName;
        var squad = Directory.CreateDirectory(Path.Combine(home, ".squad")).FullName;
        File.WriteAllText(Path.Combine(squad, "decisions.md"), HomeSecret);
        File.WriteAllText(Path.Combine(squad, "routing.md"), HomeSecret);
        File.WriteAllText(Path.Combine(squad, "config.json"), $$"""{ "version": 1, "teamRoot": "{{HomeSecret}}" }""");
        File.WriteAllText(
            Path.Combine(squad, "team.md"),
            File.ReadAllText(Path.Combine(Team, ".squad", "team.md")).Replace("Ripley", HomeSecret, StringComparison.Ordinal));
        var ripley = Directory.CreateDirectory(Path.Combine(squad, "agents", "ripley")).FullName;
        File.WriteAllText(Path.Combine(ripley, "charter.md"), HomeSecret);
        File.WriteAllText(Path.Combine(ripley, "history.md"), HomeSecret);
        return home;
    }

    /// <summary>The followed root <paramref name="resolver"/> hands out for this project, and the product's document decorator over it.</summary>
    private async Task<(SquadRoot Root, LinkedTeamDocumentProvider Documents)> FollowedRoot(SquadRootResolver resolver)
    {
        var root = Assert.IsType<SquadRoot>(AssertLinked(await resolver.ResolveAsync(ProjectInfo, Ct), SquadRootResolver.FollowedExplanation).Followed);
        return (root, new LinkedTeamDocumentProvider(new SquadDocumentProvider(new SquadRosterReader()), resolver));
    }

    private static SquadDocumentRequest Request(SquadDocumentKind kind) =>
        new(kind, kind is SquadDocumentKind.Charter or SquadDocumentKind.History ? "ripley" : null);

    private static string Describe(object result) => result switch
    {
        SquadRoster roster => string.Join('\n', roster.Members.Select(member => member.ToString()).Concat(roster.Warnings.Select(warning => warning.ToString()))),
        SquadConfig config => string.Join('\n', config.Warnings.Select(warning => warning.ToString())) + config,
        _ => result.ToString() ?? string.Empty,
    };

    private static FakeTeamRootSource NoHints() => new(_ => Task.FromResult<(string?, string?)>((null, null)));

    private static void CopyFixture(string fixture, string folder, params string[] path)
    {
        var target = Path.Combine([folder, .. path]);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(HealthReportParserTests.FixturePath(fixture), target);
    }

    /// <summary>The result is linked with exactly this explanation, which never holds a path.</summary>
    private SquadRootResolution.Linked AssertLinked(SquadRootResolution resolution, string explanation)
    {
        var linked = Assert.IsType<SquadRootResolution.Linked>(resolution);
        Assert.Equal(explanation, linked.Explanation);
        Assert.DoesNotContain(_base, linked.Explanation, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("../team", linked.Explanation, StringComparison.Ordinal);
        return linked;
    }

    private static FakeTeamRootSource Hints(string teamRoot, string? squadDirectory = null) =>
        new(_ => Task.FromResult<(string?, string?)>((teamRoot, squadDirectory ?? Path.Combine(teamRoot, ".squad"))));

    private SquadRootResolver Create(bool follow, ISquadTeamRootSource? source = null) =>
        Resolver(source ?? Hints(Team), new SquadConfigReader(), () => follow, null);

    /// <summary>A resolver over test inputs: the setting from <paramref name="follow"/>, and real identities unless <paramref name="identityOf"/> is given.</summary>
    private static SquadRootResolver Resolver(ISquadTeamRootSource source, ISquadConfigReader config, Func<bool> follow, string? home, Func<string, FileIdentity?>? identityOf = null) =>
        new(source, config, new FakeSetting(follow), new FakeFolders(home, identityOf ?? FileIdentity.Of));

    /// <summary>
    /// The product's services, with the user's settings in a test folder and the Squad CLI scripted
    /// to print the linked health fixture with its placeholder paths moved to this test's folders.
    /// </summary>
    private async Task<ServiceProvider> Product(bool follow)
    {
        if (follow)
        {
            _settings.WriteSettingsFile("""{ "followExternalSquadState": true }""");
        }

        var report = File.ReadAllText(HealthReportParserTests.FixturePath("health/linked.json"))
            .Replace("/workspace/linked/team", System.Text.Json.JsonEncodedText.Encode(Team).ToString(), StringComparison.Ordinal);
        var services = new ServiceCollection();
        services.AddSingleton<IUserDirectories>(_settings.Directories);
        services.AddSingleton<ISquadCliRunner>(new ScriptedCli(new ProcessRunResult(ProcessOutcome.Exited, 0, Encoding.UTF8.GetBytes(report), string.Empty, null)));
        services.AddWorkbenchCore();
        var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<ISettingsStore>().LoadAsync(Ct);
        Assert.Equal(follow, provider.GetRequiredService<ISettingsStore>().Current.FollowExternalSquadState);
        return provider;
    }

    private sealed class FakeSetting(Func<bool> follow) : ISquadFollowSetting
    {
        public bool FollowExternalSquadState => follow();
    }

    private sealed class FakeFolders(string? home, Func<string, FileIdentity?> identityOf) : IFolderIdentities
    {
        public string? HomeDirectory => home;

        public FileIdentity? Of(string path) => identityOf(path);
    }

    private sealed class FakeTeamRootSource(Func<CancellationToken, Task<(string?, string?)>> answer) : ISquadTeamRootSource
    {
        public Task<(string? TeamRoot, string? SquadDirectory)> ReadTeamRootAsync(string projectDirectory, CancellationToken ct) => answer(ct);
    }

    /// <summary>A config reader that reports a <c>teamRoot</c> and, unlike the real one, ignores cancellation.</summary>
    private sealed class FakeConfigReader : ISquadConfigReader
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<SquadConfig> ReadAsync(SquadRoot root, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(SquadConfig.Empty(ConfigStatus.Read) with { TeamRoot = "../team" });
        }
    }

    private sealed class CountingProvider(ISquadDocumentProvider inner) : ISquadDocumentProvider
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<SquadDocumentResult> ReadAsync(SquadRoot root, SquadDocumentRequest request, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return inner.ReadAsync(root, request, ct);
        }
    }

    /// <summary>Answers <c>--version</c> with 2.0.0 and anything else with the given result.</summary>
    private sealed class ScriptedCli(ProcessRunResult health) : ISquadCliRunner
    {
        public Task<ProcessRunResult> RunAsync(IReadOnlyList<string> arguments, string workingDirectory, CancellationToken cancellationToken) =>
            Task.FromResult(arguments is ["--version"]
                ? new ProcessRunResult(ProcessOutcome.Exited, 0, Encoding.UTF8.GetBytes("2.0.0\n"), string.Empty, null)
                : health);
    }
}
