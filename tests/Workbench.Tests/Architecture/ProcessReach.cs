using System.Reflection;
using System.Runtime.CompilerServices;
using Workbench.Core.Health;
using Workbench.Core.Processes;

namespace Workbench.Tests.Architecture;

/// <summary>
/// Which Workbench.Core types a starting type can reach, and which of them reference a process API
/// (<c>System.Diagnostics</c> or <c>Workbench.Core.Processes</c>). Used by the WB-054 AC 3 guard.
/// </summary>
/// <remarks>
/// <para>
/// A type is reached when a reached type's IL or signatures name it (generic arguments and element
/// types included), and, for a reached interface or abstract type, every Core type that implements
/// or derives from it, so a dependency injected through an interface counts as reached. Closures
/// and state machines are walked with the type that wrote them; a named nested type is its own unit.
/// </para>
/// <para>
/// The health runner's state-backend source (and, since WB-055, its team-root source; see
/// <see cref="HealthSources"/>) is walked like any other type, with one exempt edge:
/// its call to <see cref="ISquadHealthRunner.RunAsync"/>, which runs <c>squad health --json</c> by
/// design (SEC-13), and the runner it holds for that call. Any other member of the runner it uses
/// is a violation, and every other reference it makes is walked and checked, so a process started
/// inside it, or in Core code it calls, is a violation too.
/// </para>
/// <para>
/// A delegate handed in from outside the walk runs code the walk never visits (a lambda built in the
/// composition root is a closure of the composition root). So the start type may take and hold only
/// Core interfaces, and any Core code the walk did not visit that calls a reached member taking a
/// delegate (a constructor, method or field) is a violation. Test seams that only tests call stay allowed.
/// </para>
/// <para>
/// Limits (an accepted residual gap, PO decision on PR #244): the delegate scan checks declared types
/// only, and implementations are followed only for interfaces and abstract classes. So the walk does
/// not see a delegate wrapped in a non-delegate generic such as <c>Lazy&lt;T&gt;</c> (N1), a Core
/// subclass of a reached non-sealed, non-abstract class (N2), a delegate passed as <c>object</c> (N3),
/// a delegate resolved from an <c>IServiceProvider</c> (N5), reflection, or a type outside
/// Workbench.Core given in through DI.
/// </para>
/// </remarks>
internal static class ProcessReach
{
    private const BindingFlags NonPublic = BindingFlags.NonPublic;
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>The type that holds the one allowed process path: <c>SquadHealthRunner.StateBackendSource</c>.</summary>
    public static Type HealthSource { get; } =
        typeof(SquadHealthRunner).GetNestedType("StateBackendSource", NonPublic)
        ?? throw new InvalidOperationException("SquadHealthRunner.StateBackendSource was not found; update the allowed health path.");

    /// <summary>
    /// The health runner's sources that may make the exempt call: the state-backend source, and the
    /// team-root source of the linked-team resolver (WB-055), which the document decorator reaches.
    /// Each may use only <see cref="ISquadHealthRunner.RunAsync"/>.
    /// </summary>
    public static IReadOnlySet<Type> HealthSources { get; } = new HashSet<Type>
    {
        HealthSource,
        typeof(SquadHealthRunner).GetNestedType("TeamRootSource", NonPublic)
            ?? throw new InvalidOperationException("SquadHealthRunner.TeamRootSource was not found; update the allowed health path."),
    };

    /// <summary>
    /// The reached Core types, every reference from one of them to a process API or way past the
    /// walk, and the members the walk let through as the exempt health edge.
    /// </summary>
    public static (IReadOnlySet<Type> Reached, IReadOnlyList<string> Violations, IReadOnlySet<MemberInfo> Exempted) From(Type start)
    {
        var core = start.Assembly;
        var all = IlReferences.TypesOf(core).ToList();
        var units = all.Where(type => !IsGenerated(type)).ToList();
        var reached = new HashSet<Type>();
        var violations = new List<string>();
        var exempted = new HashSet<MemberInfo>();
        var queue = new Queue<Type>();

        void Reach(Type type)
        {
            foreach (var part in IlReferences.Expand(type))
            {
                var definition = part.IsGenericType ? part.GetGenericTypeDefinition() : part;
                if (definition.Assembly == core && !definition.IsGenericParameter && reached.Add(Unit(definition)))
                {
                    queue.Enqueue(Unit(definition));
                }
            }
        }

        // The one exempt edge: the health source's call to ISquadHealthRunner.RunAsync. Recorded, so a test can pin it.
        bool Exempt(Type unit, MemberInfo member)
        {
            if (!HealthSources.Contains(unit) || !IsHealthCall(member))
            {
                return false;
            }

            exempted.Add(member);
            return true;
        }

        Reach(start);
        violations.AddRange(NonInterfaceInputs(start));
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

            foreach (var type in all.Where(type => Unit(type) == unit))
            {
                var references = IlReferences.Referenced(type).ToList();
                if (HealthSources.Contains(unit))
                {
                    violations.AddRange(references
                        .Where(reference => reference.Member.DeclaringType == typeof(ISquadHealthRunner) && !IsHealthCall(reference.Member))
                        .Select(reference => $"{reference.Caller} -> {reference.Member}: only ISquadHealthRunner.RunAsync is allowed"));
                }

                var named = references
                    .Where(reference => !Exempt(unit, reference.Member))
                    .SelectMany(reference => IlReferences.TypesNamedBy(reference.Member).Select(target => (reference.Caller, Target: target)))
                    .Concat(IlReferences.SignatureTypes(type).Select(target => (Caller: type.FullName ?? type.Name, Target: target)))
                    .Where(named => !(HealthSources.Contains(unit) && named.Target == typeof(ISquadHealthRunner)));
                foreach (var (caller, target) in named)
                {
                    foreach (var part in IlReferences.Expand(target))
                    {
                        if (IsProcessApi(part))
                        {
                            violations.Add($"{caller} -> {part.FullName}");
                        }
                    }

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

    /// <summary>The exempt edge: the state-backend source's call to <see cref="ISquadHealthRunner.RunAsync"/>.</summary>
    private static bool IsHealthCall(MemberInfo member) =>
        member is MethodInfo { Name: nameof(ISquadHealthRunner.RunAsync) } method
        && method.DeclaringType == typeof(ISquadHealthRunner);

    /// <summary>The start type's constructor parameters and fields that are not Core interfaces.</summary>
    private static IEnumerable<string> NonInterfaceInputs(Type start)
    {
        foreach (var constructor in start.GetConstructors(Declared))
        {
            foreach (var parameter in constructor.GetParameters().Where(parameter => !IsCoreInterface(start, parameter.ParameterType)))
            {
                yield return $"{start.FullName}..ctor takes {parameter.ParameterType} {parameter.Name}: only Core interfaces are walked";
            }
        }

        foreach (var field in start.GetFields(Declared).Where(field => !IsCoreInterface(start, field.FieldType)))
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

    private static bool IsProcessApi(Type type) =>
        type.Namespace is { } ns
        && (ns == "System.Diagnostics" || ns.StartsWith("System.Diagnostics.", StringComparison.Ordinal) || ns == typeof(ISquadCliRunner).Namespace);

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
