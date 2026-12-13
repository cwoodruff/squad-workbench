using System.Reflection;
using System.Reflection.Emit;
using Workbench.Core.Settings;

namespace Workbench.Tests.Settings;

/// <summary>
/// The acceptance criterion "no code path reads settings from inside a project directory"
/// (SEC-08, SEC-14), proved on the compiled code of <c>Workbench.Core.Settings</c>:
/// <list type="bullet">
/// <item><description>No method there resolves anything against the current directory, which
/// for a CLI run is the project.</description></item>
/// <item><description>No method there takes a path other than <see cref="UserDirectories.ForRoot"/>,
/// the test root, which the production registration never calls.</description></item>
/// </list>
/// The settings directory is therefore derived from the user's profile only, as
/// <see cref="UserDirectoriesTests"/> shows per platform.
/// </summary>
public sealed class SettingsIsolationTests
{
    private const string SettingsNamespace = "Workbench.Core.Settings";

    /// <summary>Members that read or depend on the process's current directory.</summary>
    private static readonly (Type Type, string Name)[] CurrentDirectoryMembers =
    [
        (typeof(Directory), nameof(Directory.GetCurrentDirectory)),
        (typeof(Directory), nameof(Directory.SetCurrentDirectory)),
        (typeof(Environment), "get_" + nameof(Environment.CurrentDirectory)),
        (typeof(Environment), "set_" + nameof(Environment.CurrentDirectory)),
        (typeof(Path), nameof(Path.GetFullPath)),
        (typeof(AppContext), "get_" + nameof(AppContext.BaseDirectory)),
    ];

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opCode => opCode.Value);

    public static TheoryData<string> SettingsTypes =>
        [.. SettingsTypesWithNested().Select(type => type.FullName!)];

    [Fact]
    public void TheSettingsNamespaceIsScanned()
    {
        var names = SettingsTypesWithNested().Select(type => type.Name).ToList();

        Assert.Contains(nameof(SettingsStore), names);
        Assert.Contains(nameof(UserDirectories), names);
        Assert.Contains(nameof(SettingsServiceCollectionExtensions), names);

        // The async state machines hold the bodies of LoadAsync and SaveAsync.
        Assert.Contains(names, name => name.Contains(nameof(SettingsStore.LoadAsync), StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(SettingsTypes))]
    [Trait("Security", "SEC-08")]
    [Trait("Security", "SEC-14")]
    public void NoSettingsCodeUsesTheCurrentDirectory(string typeName)
    {
        var type = SettingsTypesWithNested().Single(candidate => candidate.FullName == typeName);

        var violations = CalledMembers(type)
            .Where(called => CurrentDirectoryMembers.Any(forbidden =>
                called.Member.DeclaringType == forbidden.Type && called.Member.Name == forbidden.Name))
            .Select(called => $"{called.Caller} calls {called.Member.DeclaringType!.Name}.{called.Member.Name}")
            .ToList();

        Assert.True(violations.Count == 0, string.Join("; ", violations));
    }

    /// <summary>Positive control: the scan finds a current-directory read when there is one.</summary>
    [Fact]
    [Trait("Security", "SEC-08")]
    [Trait("Security", "SEC-14")]
    public void TheScanFindsACurrentDirectoryRead()
    {
        var called = CalledMembers(typeof(ReadsTheCurrentDirectory)).Select(call => call.Member).ToList();

        Assert.Contains(called, member => member.DeclaringType == typeof(Directory) && member.Name == nameof(Directory.GetCurrentDirectory));
        Assert.Contains(called, member => member.DeclaringType == typeof(Path) && member.Name == nameof(Path.GetFullPath));
        Assert.Contains(called, member => member.DeclaringType == typeof(Environment) && member.Name == "get_CurrentDirectory");
    }

    /// <summary>
    /// Every non-private method in the namespace that takes a string, by type, method and
    /// parameter. A new one that could carry a project path fails here and needs review.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-08")]
    [Trait("Security", "SEC-14")]
    public void OnlyTheTestRootTakesAPath()
    {
        var stringParameters = SettingsTypesWithNested()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Cast<MethodBase>()
                .Concat(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)))
            .Where(method => !method.IsPrivate && !method.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute)))
            .SelectMany(method => method.GetParameters()
                .Where(parameter => parameter.ParameterType == typeof(string))
                .Select(parameter => $"{method.DeclaringType!.Name}.{method.Name}({parameter.Name})"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                // The load result reports where a corrupt file was kept and why; nothing reads from it.
                "SettingsLoadResult..ctor(BackupPath)",
                "SettingsLoadResult..ctor(Problem)",

                // The options name, which the factory ignores.
                "SettingsOptionsFactory.Create(name)",

                // The test root.
                "UserDirectories.ForRoot(root)",
            ],
            stringParameters);
    }

    [Fact]
    [Trait("Security", "SEC-08")]
    [Trait("Security", "SEC-14")]
    public void TheProductionRegistrationNeverUsesTheTestRoot()
    {
        var registration = typeof(SettingsServiceCollectionExtensions);
        var types = SettingsTypesWithNested().Where(type => type == registration || type.DeclaringType == registration);

        var called = types.SelectMany(CalledMembers).Select(call => call.Member).ToList();

        Assert.Contains(called, member => member.Name == nameof(UserDirectories.ForCurrentUser));
        Assert.DoesNotContain(called, member => member.Name == nameof(UserDirectories.ForRoot));
    }

    private static IEnumerable<Type> SettingsTypesWithNested()
    {
        static IEnumerable<Type> WithNested(Type type) =>
            [type, .. type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(WithNested)];

        return typeof(SettingsStore).Assembly.GetTypes()
            .Where(type => type.DeclaringType is null && type.Namespace == SettingsNamespace)
            .SelectMany(WithNested);
    }

    /// <summary>Every method, constructor and field a type's own method bodies call or load, decoded from IL.</summary>
    private static IEnumerable<(string Caller, MemberInfo Member)> CalledMembers(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var bodies = type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)).Concat(type.TypeInitializer is { } cctor ? [cctor] : []);

        foreach (var method in bodies)
        {
            var il = method.GetMethodBody()?.GetILAsByteArray();
            if (il is null)
            {
                continue;
            }

            var position = 0;
            while (position < il.Length)
            {
                short value = il[position++];
                if (value == 0xFE)
                {
                    value = unchecked((short)(0xFE00 | il[position++]));
                }

                var opCode = OpCodesByValue[value];
                if (opCode.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineTok)
                {
                    var token = BitConverter.ToInt32(il, position);
                    var member = type.Module.ResolveMember(
                        token,
                        method.DeclaringType!.IsGenericType ? method.DeclaringType.GetGenericArguments() : null,
                        method.IsGenericMethod ? method.GetGenericArguments() : null);
                    if (member is not null)
                    {
                        yield return ($"{type.Name}.{method.Name}", member);
                    }
                }

                position += OperandSize(opCode, il, position);
            }
        }
    }

    private static int OperandSize(OpCode opCode, byte[] il, int position) => opCode.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
        _ => 4,
    };

    /// <summary>The positive control's subject.</summary>
    private static class ReadsTheCurrentDirectory
    {
        public static string Read() =>
            Directory.GetCurrentDirectory() + Path.GetFullPath("settings.json") + Environment.CurrentDirectory;
    }
}
