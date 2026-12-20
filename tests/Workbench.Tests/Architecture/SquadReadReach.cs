using System.Reflection;

namespace Workbench.Tests.Architecture;

/// <summary>
/// Which product types can reach a Squad read, and the edges by which reader access could leave
/// them. Used by the risk 13 guard in <see cref="SquadReadIsolationTests"/>, which pins every result.
/// </summary>
/// <remarks>
/// <para>
/// Units are outermost types: closures, state machines and nested types belong to the type that
/// declares them (<see cref="IlReferences.Owner"/>). A unit <em>names</em> a type when its signatures
/// or its IL name it, generic arguments and element types included.
/// </para>
/// <para>
/// <b>Readers.</b> The seeds (the guarded contracts) and every type that implements one are readers.
/// Then, until nothing changes: a unit that names a reader is a reader, and a product interface or
/// base class of a reader is a reader too, so a call through it counts. Namespaces play no part.
/// Boundaries are never made readers by what they name: composition roots, which register readers,
/// and gated types (the Squad tab), which read only once the user opens the tab.
/// </para>
/// <para>
/// <b>Root calls.</b> A composition root may name and construct readers and gated types, but any
/// other member of one that it uses (a method, property or field), in its own code or in a lambda it
/// registers, is reported. A delegate built there that calls a reader would run the read wherever it
/// is handed, whatever type carries it (<c>Func</c>, <c>Lazy&lt;T&gt;</c> or <c>object</c>), so this is
/// the scan that stops the composition root passing reader access out. A root may also be gated: the
/// Squad tab's factory runs on every detail-screen build, so it is analyzed as a root as well, and a
/// read in its own body, or a gated member it uses on the tab it builds, is reported.
/// </para>
/// <para>
/// <b>Delegates out.</b> A reader or gated type that hands a delegate to a product type that is
/// neither a reader nor a boundary (a member taking or holding a delegate) is reported, since that
/// code then runs the delegate unseen.
/// </para>
/// <para>
/// <b>Gated uses.</b> Who names a gated type, and which of its members they use, so a caller cannot
/// trigger a gated read from somewhere new without the pins changing.
/// </para>
/// </remarks>
internal static class SquadReadReach
{
    public sealed record Result(
        IReadOnlySet<Type> Readers,
        IReadOnlyList<(Type Owner, Type Named)> BoundaryNames,
        IReadOnlyList<(Type Owner, MemberInfo Member)> RootCalls,
        IReadOnlyList<(Type Owner, MemberInfo Member)> DelegatesOut,
        IReadOnlyList<(Type Owner, Type Named)> GatedNamers,
        IReadOnlyList<(Type Owner, MemberInfo Member)> GatedUses);

    /// <summary>Runs the analysis over <paramref name="universe"/>: every type, nested ones included, of the code being checked.</summary>
    public static Result Analyze(IReadOnlyCollection<Type> universe, IReadOnlySet<Type> seeds, IReadOnlySet<Type> roots, IReadOnlySet<Type> gated)
    {
        var units = universe.Select(IlReferences.Owner).ToHashSet();
        var boundaries = roots.Union(gated).ToHashSet();
        var byUnit = universe.GroupBy(IlReferences.Owner).ToDictionary(group => group.Key, group => group.ToList());

        Type? UnitOf(Type type)
        {
            if (type.IsGenericParameter)
            {
                return null;
            }

            var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
            var unit = IlReferences.Owner(definition);
            return units.Contains(unit) ? unit : null;
        }

        var names = byUnit.ToDictionary(
            pair => pair.Key,
            pair => pair.Value
                .SelectMany(type => IlReferences.SignatureTypes(type)
                    .Concat(IlReferences.Referenced(type).SelectMany(reference => IlReferences.TypesNamedBy(reference.Member))))
                .SelectMany(IlReferences.Expand)
                .Select(UnitOf)
                .OfType<Type>()
                .Where(named => named != pair.Key)
                .ToHashSet());

        var supertypes = byUnit.ToDictionary(
            pair => pair.Key,
            pair => pair.Value
                .SelectMany(type => type.GetInterfaces().Append(type.BaseType).OfType<Type>())
                .Select(UnitOf)
                .OfType<Type>()
                .Where(super => super != pair.Key && !boundaries.Contains(super))
                .ToHashSet());

        // Members taking or holding a delegate that each unit uses on another product unit.
        var handsDelegates = byUnit.ToDictionary(
            pair => pair.Key,
            pair => pair.Value
                .SelectMany(IlReferences.Referenced)
                .Where(reference => TakesDelegate(reference.Member))
                .Select(reference => (reference.Member, Target: reference.Member.DeclaringType is { } declaring ? UnitOf(declaring) : null))
                .Where(handed => handed.Target is not null && handed.Target != pair.Key)
                .Select(handed => (handed.Member, Target: handed.Target!))
                .ToList());

        var readers = seeds.Select(seed => UnitOf(seed) ?? seed).ToHashSet();
        foreach (var type in universe.Where(type => !type.IsGenericParameter && seeds.Any(seed => seed != type && seed.IsAssignableFrom(type))))
        {
            readers.Add(IlReferences.Owner(type));
        }

        bool changed;
        do
        {
            changed = false;
            foreach (var unit in byUnit.Keys.Where(unit => !readers.Contains(unit) && !boundaries.Contains(unit)))
            {
                if (names[unit].Overlaps(readers))
                {
                    changed |= readers.Add(unit);
                }
            }

            foreach (var reader in readers.ToList().Where(byUnit.ContainsKey))
            {
                foreach (var super in supertypes[reader])
                {
                    changed |= readers.Add(super);
                }
            }
        }
        while (changed);

        var boundaryNames = boundaries
            .Where(byUnit.ContainsKey)
            .SelectMany(boundary => names[boundary].Where(readers.Contains).Select(named => (boundary, named)))
            .ToList();

        var rootCalls = new List<(Type, MemberInfo)>();
        foreach (var root in roots.Where(byUnit.ContainsKey))
        {
            foreach (var type in byUnit[root])
            {
                foreach (var (_, member) in IlReferences.Referenced(type))
                {
                    if (member is FieldInfo or MethodInfo
                        && member.DeclaringType is { } declaring
                        && UnitOf(declaring) is { } target
                        && target != root
                        && (readers.Contains(target) || gated.Contains(target)))
                    {
                        rootCalls.Add((root, member));
                    }
                }
            }
        }

        var delegatesOut = readers.Union(gated)
            .Where(byUnit.ContainsKey)
            .SelectMany(source => handsDelegates[source].Where(handed => !readers.Contains(handed.Target) && !boundaries.Contains(handed.Target))
                .Select(handed => (source, handed.Member)))
            .ToList();

        var gatedNamers = byUnit.Keys
            .Where(unit => !gated.Contains(unit))
            .SelectMany(unit => names[unit].Where(gated.Contains).Select(named => (unit, named)))
            .ToList();

        var gatedUses = byUnit
            .Where(pair => !gated.Contains(pair.Key))
            .SelectMany(pair => pair.Value
                .SelectMany(IlReferences.Referenced)
                .Where(reference => reference.Member is not Type && reference.Member.DeclaringType is { } declaring && UnitOf(declaring) is { } target && gated.Contains(target))
                .Select(reference => (pair.Key, reference.Member)))
            .ToList();

        return new Result(readers, boundaryNames, rootCalls, delegatesOut, gatedNamers, gatedUses);
    }

    /// <summary>Every type, nested and compiler-generated ones included, of the given assemblies.</summary>
    public static List<Type> TypesOf(params Assembly[] assemblies) => [.. assemblies.SelectMany(IlReferences.TypesOf)];

    /// <summary>Every type whose outermost type is one of <paramref name="owners"/>: a fixture's own universe.</summary>
    public static List<Type> TypesOwnedBy(params Type[] owners) =>
        [.. IlReferences.TypesOf(owners[0].Assembly).Where(type => owners.Contains(IlReferences.Owner(type)))];

    /// <summary>A member, as a pin or a report names it: <c>Type.Member</c>.</summary>
    public static string Describe(MemberInfo member) =>
        $"{(member.DeclaringType is { } declaring ? Name(declaring) : "?")}.{member.Name}";

    /// <summary>A type's full name without generic arity or arguments.</summary>
    public static string Name(Type type)
    {
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        var name = definition.FullName ?? definition.Name;
        var tick = name.IndexOf('`', StringComparison.Ordinal);
        return tick < 0 ? name : name[..tick];
    }

    private static bool TakesDelegate(MemberInfo member) => member switch
    {
        MethodBase method => method.GetParameters().Any(parameter => HasDelegate(parameter.ParameterType)),
        FieldInfo field => HasDelegate(field.FieldType),
        _ => false,
    };

    private static bool HasDelegate(Type type) =>
        IlReferences.Expand(type).Any(part => !part.IsGenericParameter && typeof(Delegate).IsAssignableFrom(part.IsByRef ? part.GetElementType() : part));
}
