using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Workbench.Core.Health;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.Architecture;

/// <summary>
/// Which Workbench.Core types the given starting types can reach, and every place one of them can
/// open a file other than through <see cref="ConfinedFile"/>. Used by the WB-055 AC 1 guard.
/// </summary>
/// <remarks>
/// <para>A type is reached when a reached type's IL or signatures name it (generic arguments and
/// element types included), and, for a reached interface or abstract type, every Core type that
/// implements or derives from it, so a dependency injected through an interface counts. Closures and
/// state machines are walked with the type that wrote them; a named nested type is its own unit.</para>
/// <para>A file open is any member of <see cref="File"/> other than metadata queries, any member of
/// <see cref="FileStream"/>, of Core's <c>RegularFile</c> or of a memory-mapped file, a
/// <see cref="FileInfo"/> open or create method, a <see cref="StreamReader"/> or
/// <see cref="StreamWriter"/> constructor that takes a path, and any platform call
/// (<c>extern</c> method).</para>
/// <para>Every reached type is walked, <see cref="ConfinedFile"/>, <see cref="FileIdentity"/> and the
/// health runner's team-root source included. The only calls let through are the pinned edges in
/// <see cref="Pinned"/>: one named caller member, one named target member, and for a platform call
/// one library entry point. A pinned edge is not followed (its target is the file-open primitive
/// itself, or the health runner, SEC-13), any other member of a pinned target that the caller uses is
/// a violation, and the walk returns the edges it let through so a test can pin them.</para>
/// <para>A delegate handed in from outside the walk runs code the walk never visits (a lambda built in
/// the composition root is a closure of the composition root). So each start type may take and hold
/// only Core interfaces, and any Core code the walk did not visit that calls a reached member taking
/// a delegate (a constructor, method or field) is a violation. Test seams that only tests call stay
/// allowed. This is the guard of #244's <c>ProcessReach</c>.</para>
/// <para>Limits (an accepted residual gap, PO decision: PR #245 narrows its file-open scan claim).
/// The scan proves only the above: the reached types, interface and abstract-class implementations,
/// the start types' interface pin, the declared-delegate scan, and the pinned member edges. It does
/// not prove that no other way to open a file exists. The delegate scan checks declared types only,
/// and implementations are followed only for interfaces and abstract classes, so it does not see a
/// delegate wrapped in a non-delegate generic such as <c>Lazy&lt;T&gt;</c> (N1), a Core subclass of a
/// reached non-sealed, non-abstract class (N2), a delegate passed as <c>object</c> (N3), or a delegate
/// resolved from an <c>IServiceProvider</c> (N5). A pin names a caller member and a target member,
/// not the arguments or the order of checks, so a pinned caller misusing its own allowed call (P1) is
/// left to the behavior tests of <see cref="ConfinedFile"/> and the readers. Reflection and types
/// outside Workbench.Core given in through DI are not seen either.</para>
/// </remarks>
internal static class FileOpenReach
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>Members of <see cref="File"/> that query metadata and open nothing.</summary>
    private static readonly HashSet<string> FileMetadata = new(StringComparer.Ordinal)
    {
        nameof(File.Exists), nameof(File.GetAttributes), nameof(File.ResolveLinkTarget),
    };

    private static readonly HashSet<string> FileInfoOpens = new(StringComparer.Ordinal)
    {
        nameof(FileInfo.Open), nameof(FileInfo.OpenRead), nameof(FileInfo.OpenText), nameof(FileInfo.OpenWrite),
        nameof(FileInfo.Create), nameof(FileInfo.CreateText), nameof(FileInfo.AppendText),
    };

    /// <summary>The health runner's team-root source: <c>SquadHealthRunner.TeamRootSource</c>.</summary>
    public static Type TeamRootSource { get; } =
        typeof(SquadHealthRunner).GetNestedType("TeamRootSource", BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("SquadHealthRunner.TeamRootSource was not found; update the pinned health edge.");

    /// <summary>
    /// The only file-open (and health) calls the walk lets through, as
    /// <c>caller type.member -&gt; target type.member [library!entry point]</c>.
    /// </summary>
    public static IReadOnlySet<string> Pinned { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        // ConfinedFile (SEC-07): the one confined open, and asking the handle where it is.
        "Workbench.Core.SquadContext.ConfinedFile.ReadAsync -> Workbench.Core.IO.RegularFile.OpenForRead",
        "Workbench.Core.SquadContext.ConfinedFile.ReadAsync -> Workbench.Core.IO.OpenedFilePath.Of",
        "Workbench.Core.SquadContext.ConfinedFile.ReadAsync -> Workbench.Core.IO.OpenedFilePath.OfDirectory",

        // FileIdentity (risk 9): stat and statfs on Unix, which open nothing.
        "Workbench.Core.SquadContext.FileIdentity+Unix.Stat -> Workbench.Core.SquadContext.FileIdentity+Unix.MacStat [libc!stat]",
        "Workbench.Core.SquadContext.FileIdentity+Unix.Stat -> Workbench.Core.SquadContext.FileIdentity+Unix.MacStat64 [libc!stat$INODE64]",
        "Workbench.Core.SquadContext.FileIdentity+Unix.Stat -> Workbench.Core.SquadContext.FileIdentity+Unix.LinuxStat [libc.so.6!stat]",
        "Workbench.Core.SquadContext.FileIdentity+Unix.Stat -> Workbench.Core.SquadContext.FileIdentity+Unix.LinuxXStat [libc.so.6!__xstat]",
        "Workbench.Core.SquadContext.FileIdentity+Unix.StatFs -> Workbench.Core.SquadContext.FileIdentity+Unix.MacStatFs [libc!statfs]",
        "Workbench.Core.SquadContext.FileIdentity+Unix.StatFs -> Workbench.Core.SquadContext.FileIdentity+Unix.MacStatFs64 [libc!statfs$INODE64]",

        // FileIdentity on Windows: the folder opened for its attributes, then its file ID.
        "Workbench.Core.SquadContext.FileIdentity+Windows.Of -> Workbench.Core.SquadContext.FileIdentity+Windows.CreateFile [kernel32.dll!CreateFileW]",
        "Workbench.Core.SquadContext.FileIdentity+Windows.Of -> Workbench.Core.SquadContext.FileIdentity+Windows.GetFileInformationByHandleEx [kernel32.dll!GetFileInformationByHandleEx]",

        // The team-root source runs squad health --json by design (SEC-13).
        "Workbench.Core.Health.SquadHealthRunner+TeamRootSource.ReadTeamRootAsync -> Workbench.Core.Health.ISquadHealthRunner.RunAsync",

        // So does #244's state-backend source, which the document decorator reaches through BackendAwareDocumentProvider.
        "Workbench.Core.Health.SquadHealthRunner+StateBackendSource.ReadStateBackendAsync -> Workbench.Core.Health.ISquadHealthRunner.RunAsync",
    };

    /// <summary>
    /// The reached Core types, every reference from one of them to a file-open API or a way past the
    /// walk, and the pinned edges the walk let through.
    /// </summary>
    public static (IReadOnlySet<Type> Reached, IReadOnlyList<string> Violations, IReadOnlySet<string> Exempted) From(params Type[] starts) =>
        From(Pinned, starts);

    /// <summary>As <see cref="From(Type[])"/>, with <paramref name="pinned"/> as the pinned edges (fixtures use their own).</summary>
    public static (IReadOnlySet<Type> Reached, IReadOnlyList<string> Violations, IReadOnlySet<string> Exempted) From(IReadOnlySet<string> pinned, params Type[] starts)
    {
        var core = starts[0].Assembly;
        var all = IlReferences.TypesOf(core).ToList();
        var units = all.Where(type => !IsGenerated(type)).ToList();
        var reached = new HashSet<Type>();
        var violations = new List<string>();
        var exempted = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<Type>();

        void Reach(Type type)
        {
            foreach (var part in IlReferences.Expand(type))
            {
                var definition = part.IsGenericType ? part.GetGenericTypeDefinition() : part;
                if (!definition.IsGenericParameter && definition.Assembly == core && reached.Add(Unit(definition)))
                {
                    queue.Enqueue(Unit(definition));
                }
            }
        }

        foreach (var start in starts)
        {
            Reach(start);
            violations.AddRange(NonInterfaceInputs(start));
        }

        var delegateInputs = new List<(Type Unit, MemberInfo Member)>();
        while (queue.TryDequeue(out var unit))
        {
            delegateInputs.AddRange(DelegateInputs(unit).Select(member => (unit, member)));
            if (unit.IsInterface || unit.IsAbstract)
            {
                foreach (var implementation in units.Where(type => type != unit && Implements(type, unit)))
                {
                    Reach(implementation);
                }
            }

            // The targets of this unit's pinned edges (other than itself) are reached only through those edges.
            var pinnedTargets = PinnedTargetsOf(pinned, unit);
            foreach (var type in all.Where(type => Unit(type) == unit))
            {
                foreach (var (caller, member) in IlReferences.Referenced(type))
                {
                    var edge = Edge(unit, type, caller, member);
                    if (pinned.Contains(edge))
                    {
                        exempted.Add(edge);
                        continue;
                    }

                    if (member.DeclaringType is { } declaring && pinnedTargets.Contains(declaring.FullName ?? declaring.Name))
                    {
                        violations.Add($"{edge}: only the pinned members of {declaring.FullName} are allowed");
                        continue;
                    }

                    if (IsFileOpen(member))
                    {
                        violations.Add(edge);
                    }

                    foreach (var target in IlReferences.TypesNamedBy(member).Where(target => !IsPinnedTarget(pinnedTargets, target)))
                    {
                        Reach(target);
                    }
                }

                foreach (var target in IlReferences.SignatureTypes(type).Where(target => !IsPinnedTarget(pinnedTargets, target)))
                {
                    Reach(target);
                }
            }
        }

        // A delegate passed into reached code by Core code the walk did not visit (the composition
        // root, say) runs that code unseen: every such call is a violation.
        foreach (var type in all.Where(type => !reached.Contains(Unit(type))))
        {
            foreach (var (caller, member) in IlReferences.Referenced(type))
            {
                foreach (var input in delegateInputs.Where(input => SameMember(input.Member, member)))
                {
                    violations.Add($"{caller} -> {input.Unit.FullName}.{input.Member.Name}: passes a delegate the walk does not visit");
                }
            }
        }

        return (reached, violations, exempted);
    }

    /// <summary>
    /// A reference as a pinned-edge string: the unit and the source member it was written in (a
    /// lambda, local function or state machine counts as the member that wrote it), then the target.
    /// </summary>
    private static string Edge(Type unit, Type type, string caller, MemberInfo member)
    {
        var method = caller[((type.FullName ?? type.Name).Length + 1)..];
        var written = SourceName(method) ?? (IsGenerated(type) ? SourceName(type.Name) : null) ?? method;
        var target = $"{member.DeclaringType?.FullName}.{member.Name}";
        if (member is MethodInfo info && info.GetCustomAttribute<DllImportAttribute>() is { } import)
        {
            target += $" [{import.Value}!{import.EntryPoint ?? info.Name}]";
        }

        return $"{unit.FullName}.{written} -> {target}";
    }

    /// <summary>The source member a compiler-generated name was written in: <c>Name</c> in <c>&lt;Name&gt;d__3</c>; null when there is none.</summary>
    private static string? SourceName(string generated)
    {
        if (!generated.StartsWith('<'))
        {
            return null;
        }

        var end = generated.IndexOf('>', StringComparison.Ordinal);
        return end > 1 ? generated[1..end] : null;
    }

    private static HashSet<string> PinnedTargetsOf(IReadOnlySet<string> pinned, Type unit)
    {
        var prefix = unit.FullName + ".";
        return pinned
            .Where(edge => edge.StartsWith(prefix, StringComparison.Ordinal))
            .Select(edge => edge[(edge.IndexOf(" -> ", StringComparison.Ordinal) + 4)..].Split(' ')[0])
            .Select(target => target[..target.LastIndexOf('.')])
            .Where(target => target != unit.FullName)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static bool IsPinnedTarget(HashSet<string> pinnedTargets, Type target) =>
        IlReferences.Expand(target).Any(part => pinnedTargets.Contains(part.FullName ?? part.Name));

    private static bool IsFileOpen(MemberInfo member)
    {
        var declaring = member.DeclaringType;
        if (declaring is null)
        {
            return false;
        }

        if (member is MethodBase { Attributes: var attributes } && (attributes & MethodAttributes.PinvokeImpl) != 0)
        {
            return true;
        }

        if (declaring == typeof(File))
        {
            return !FileMetadata.Contains(member.Name);
        }

        if (declaring == typeof(FileStream) || declaring.FullName == "Workbench.Core.IO.RegularFile"
            || declaring.Namespace == "System.IO.MemoryMappedFiles")
        {
            return true;
        }

        if (declaring == typeof(FileInfo))
        {
            return FileInfoOpens.Contains(member.Name);
        }

        return (declaring == typeof(StreamReader) || declaring == typeof(StreamWriter))
            && member is ConstructorInfo constructor
            && constructor.GetParameters() is [{ ParameterType: var first }, ..]
            && first == typeof(string);
    }

    /// <summary>The start type's constructor parameters and fields that are not Core interfaces (constants hold no code).</summary>
    private static IEnumerable<string> NonInterfaceInputs(Type start)
    {
        foreach (var constructor in start.GetConstructors(Declared))
        {
            foreach (var parameter in constructor.GetParameters().Where(parameter => !IsCoreInterface(start, parameter.ParameterType)))
            {
                yield return $"{start.FullName}..ctor takes {parameter.ParameterType} {parameter.Name}: only Core interfaces are walked";
            }
        }

        foreach (var field in start.GetFields(Declared).Where(field => !field.IsLiteral && !IsCoreInterface(start, field.FieldType)))
        {
            yield return $"{start.FullName}.{field.Name} holds {field.FieldType}: only Core interfaces are walked";
        }
    }

    /// <summary>A reached type's members that take a delegate from code outside it: methods, constructors, fields and property setters.</summary>
    private static IEnumerable<MemberInfo> DelegateInputs(Type unit)
    {
        var methods = unit.GetMethods(Declared).Cast<MethodBase>().Concat(unit.GetConstructors(Declared))
            .Where(method => method.GetParameters().Any(parameter => HasDelegate(parameter.ParameterType)));
        var fields = unit.GetFields(Declared).Where(field => HasDelegate(field.FieldType));
        return methods.Concat<MemberInfo>(fields);
    }

    private static bool SameMember(MemberInfo input, MemberInfo reference) =>
        input.Module == reference.Module && input.MetadataToken == reference.MetadataToken;

    private static bool IsCoreInterface(Type start, Type type) => type.IsInterface && type.Assembly == start.Assembly;

    private static bool HasDelegate(Type type) => IlReferences.Expand(type).Any(part => typeof(Delegate).IsAssignableFrom(part));

    /// <summary>The type a closure or state machine belongs to; a named type is its own unit.</summary>
    private static Type Unit(Type type)
    {
        while (IsGenerated(type) && type.DeclaringType is { } outer)
        {
            type = outer;
        }

        return type;
    }

    private static bool IsGenerated(Type type) =>
        type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) || type.Name.StartsWith('<');

    private static bool Implements(Type type, Type contract) =>
        contract.IsGenericTypeDefinition
            ? type.GetInterfaces().Append(type.BaseType).OfType<Type>()
                .Any(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == contract)
            : contract.IsAssignableFrom(type);
}
