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
/// A type is reached when a reached type's IL or signatures name it (generic arguments and element
/// types included), and, for a reached interface or abstract type, every Core type that implements
/// or derives from it, so a dependency injected through an interface counts as reached. Closures
/// and state machines are walked with the type that wrote them; a named nested type is its own unit.
/// The health runner's state-backend source is the one exception: it is recorded as reached and not
/// walked, because it runs <c>squad health --json</c> by design (SEC-13).
/// </remarks>
internal static class ProcessReach
{
    private const BindingFlags NonPublic = BindingFlags.NonPublic;

    /// <summary>The one allowed process path, by name: <c>SquadHealthRunner.StateBackendSource</c>.</summary>
    public static Type HealthSource { get; } =
        typeof(SquadHealthRunner).GetNestedType("StateBackendSource", NonPublic)
        ?? throw new InvalidOperationException("SquadHealthRunner.StateBackendSource was not found; update the allowed health path.");

    /// <summary>The reached Core types, and every reference from one of them to a process API.</summary>
    public static (IReadOnlySet<Type> Reached, IReadOnlyList<string> Violations) From(Type start)
    {
        var core = start.Assembly;
        var all = IlReferences.TypesOf(core).ToList();
        var units = all.Where(type => !IsGenerated(type)).ToList();
        var reached = new HashSet<Type>();
        var violations = new List<string>();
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

        Reach(start);
        while (queue.TryDequeue(out var unit))
        {
            if (unit == HealthSource)
            {
                continue;
            }

            if (unit.IsInterface || unit.IsAbstract)
            {
                foreach (var implementation in units.Where(type => type != unit && Implements(type, unit)))
                {
                    Reach(implementation);
                }
            }

            foreach (var type in all.Where(type => Unit(type) == unit))
            {
                var named = IlReferences.Referenced(type)
                    .SelectMany(reference => IlReferences.TypesNamedBy(reference.Member).Select(target => (reference.Caller, Target: target)))
                    .Concat(IlReferences.SignatureTypes(type).Select(target => (Caller: type.FullName ?? type.Name, Target: target)));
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

        return (reached, violations);
    }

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
