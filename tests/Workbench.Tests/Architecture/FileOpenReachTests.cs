namespace Workbench.Tests.Architecture;

/// <summary>
/// The WB-055 AC 1 walk's guards against code it cannot see, run on fixtures in this assembly (the
/// walk stays inside the start type's assembly), as #244's <c>ProcessReachTests</c> does for its walk:
/// the start type may take only interfaces from that assembly, and code outside the walk may not pass
/// a delegate into reached code.
/// </summary>
public sealed class FileOpenReachTests
{
    /// <summary>A delegate parameter on the start type is flagged, whoever builds it.</summary>
    [Fact]
    public void TheStartTypeMayTakeOnlyInterfacesFromItsAssembly()
    {
        var (_, violations, _) = FileOpenReach.From(typeof(FileReachFixtureProvider));

        Assert.Contains(violations, violation => violation.Contains("..ctor takes System.Func", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("holds System.Func", StringComparison.Ordinal));
    }

    /// <summary>A delegate built by code the walk did not visit (the fixture's composition root) and passed in is flagged.</summary>
    [Fact]
    public void CodeOutsideTheWalkMayNotPassADelegateIn()
    {
        var (reached, violations, _) = FileOpenReach.From(typeof(FileReachFixtureProvider));

        Assert.DoesNotContain(typeof(FileReachFixtureRoot), reached);
        Assert.Contains(violations, violation => violation.StartsWith($"{typeof(FileReachFixtureRoot).FullName}.Build -> ", StringComparison.Ordinal)
            && violation.EndsWith("passes a delegate the walk does not visit", StringComparison.Ordinal));
    }

    /// <summary>
    /// A pinned edge lets through one call: from its own caller member to its own target member. The
    /// same target from another member, another member of the target, and the target's own opens
    /// (it is not followed) are handled as the walk documents.
    /// </summary>
    [Fact]
    public void APinnedEdgeLetsThroughOnlyItsOwnCallerAndTarget()
    {
        var user = typeof(FileReachFixtureUser).FullName;
        var primitive = typeof(FileReachFixturePrimitive).FullName;
        var edge = $"{user}.Read -> {primitive}.Open";

        var (reached, violations, exempted) = FileOpenReach.From(new HashSet<string>(StringComparer.Ordinal) { edge }, typeof(FileReachFixtureUser));

        Assert.Equal([edge], exempted);
        Assert.DoesNotContain(typeof(FileReachFixturePrimitive), reached);
        Assert.Contains($"{user}.ReadAgain -> {primitive}.Open: only the pinned members of {primitive} are allowed", violations);
        Assert.Contains($"{user}.ReadOther -> {primitive}.OpenOther: only the pinned members of {primitive} are allowed", violations);
        Assert.Equal(2, violations.Count);
    }

    /// <summary>A reached type that is not a start type is held to the delegate rule too: its delegate input, fed from outside the walk, is flagged.</summary>
    [Fact]
    public void ADelegateHandedToAReachedTypeThatIsNotTheStartIsFlagged()
    {
        var (reached, violations, _) = FileOpenReach.From(typeof(FileReachFixtureHolder));

        Assert.Contains(typeof(FileReachFixtureSetting), reached);
        Assert.DoesNotContain(violations, violation => violation.Contains("only Core interfaces are walked", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.StartsWith($"{typeof(FileReachFixtureRoot).FullName}.BuildSetting -> ", StringComparison.Ordinal)
            && violation.EndsWith("passes a delegate the walk does not visit", StringComparison.Ordinal));
    }
}

internal interface IFileReachFixtureReader
{
    public int Read();
}

internal interface IFileReachFixtureSetting
{
    public bool On { get; }
}

internal sealed class FileReachFixtureProvider(IFileReachFixtureReader reader, Func<int> injected)
{
    public int Read() => reader.Read() + injected();
}

internal sealed class FileReachFixtureSetting(Func<bool> read) : IFileReachFixtureSetting
{
    public bool On => read();
}

internal sealed class FileReachFixtureHolder(IFileReachFixtureSetting setting)
{
    public bool On => setting.On;
}

internal static class FileReachFixtureRoot
{
    public static FileReachFixtureProvider Build(IFileReachFixtureReader reader) => new(reader, () => 0);

    public static FileReachFixtureHolder BuildSetting() => new(new FileReachFixtureSetting(() => true));
}

internal static class FileReachFixturePrimitive
{
    public static string Open(string path) => File.ReadAllText(path);

    public static string OpenOther(string path) => File.ReadAllText(path);
}

internal static class FileReachFixtureUser
{
    public static string Read(string path) => FileReachFixturePrimitive.Open(path);

    public static string ReadAgain(string path) => FileReachFixturePrimitive.Open(path);

    public static string ReadOther(string path) => FileReachFixturePrimitive.OpenOther(path);
}
