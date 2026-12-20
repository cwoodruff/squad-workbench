using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;

namespace Workbench.Tests.Architecture;

/// <summary>
/// Only <c>Workbench.Core.Processes.ProcessTree</c> may call <see cref="Process.Kill(bool)"/> (#233,
/// #238). On macOS, <c>Kill(entireProcessTree: true)</c> stops the tree with SIGSTOP before killing
/// it, and the kernel can then send SIGHUP to every process in our group: on a CI runner that kills
/// the runner, in the app it kills the app. Every other caller goes through <c>ProcessTree.Kill</c>,
/// which never stops a process.
/// </summary>
/// <remarks>
/// The scan reads the IL of every method in the built assembly of every project under <c>src/</c>
/// and <c>tests/</c>, so test code is covered too: the runner was hung up through a test helper.
/// Any call of <c>Process.Kill(Boolean)</c> counts, whatever its argument, so a variable argument
/// cannot hide a <c>true</c>; <c>Kill()</c> ends one process and is allowed. Closures, lambdas and
/// state machines count as the type that wrote them. <see cref="TreeKillCanary"/> is the positive
/// control.
/// </remarks>
public sealed class TreeKillTests
{
    private const string ProcessTreeType = "Workbench.Core.Processes.ProcessTree";
    private const string CanaryType = "Workbench.Tests.Architecture.TreeKillCanary";

    /// <summary>The only type in each assembly allowed to call <c>Process.Kill(Boolean)</c>.</summary>
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        ["Workbench.Core"] = ProcessTreeType,
        ["Workbench.Tests"] = CanaryType,
    };

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opCode => opCode.Value);

    /// <summary>Every project under <c>src/</c> and <c>tests/</c>, so a new project is scanned without editing this test.</summary>
    public static TheoryData<string> ScannedAssemblies => [.. ProductProjectNames().Concat(TestProjectNames())];

    [Fact]
    public void EveryProjectUnderSrcAndTestsIsScanned()
    {
        var names = ProductProjectNames().Concat(TestProjectNames()).ToHashSet(StringComparer.Ordinal);

        Assert.Superset(
            new HashSet<string>(StringComparer.Ordinal)
            {
                "Workbench.Core", "Workbench.App", "Workbench.Cli",
                "Workbench.Tests", "Workbench.Copilot.Tests", "Workbench.FakeAgent", "Workbench.FakeSquad", "Workbench.JournalWriter", "Workbench.Recorder",
            },
            names);
        Assert.All(names, name => Assert.True(File.Exists(BuiltAssemblyPath(name)), $"{BuiltAssemblyPath(name)} is missing: build Workbench.sln for this configuration first."));
    }

    [Theory]
    [MemberData(nameof(ScannedAssemblies))]
    public void NoTypeButProcessTreeCallsProcessKillWithATreeArgument(string assemblyName)
    {
        var path = BuiltAssemblyPath(assemblyName);
        Assert.True(File.Exists(path), $"{path} is missing: build Workbench.sln for this configuration first.");

        var allowed = Allowed.GetValueOrDefault(assemblyName);
        var violations = TreeKillCallers(path)
            .Where(caller => caller.Owner != allowed)
            .Select(caller => caller.Method)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(
            violations.Count == 0,
            $"{assemblyName}.dll calls Process.Kill(Boolean) outside ProcessTree; on macOS a tree kill stops the tree first, which can hang up our process group (#233). Call ProcessTree.Kill instead: {string.Join(", ", violations)}");
    }

    /// <summary>
    /// Positive control: the scan finds the canary in this assembly and <c>ProcessTree</c> in Core,
    /// each only in its own type.
    /// </summary>
    [Fact]
    public void TheScanFindsTheCanaryAndProcessTree()
    {
        Assert.Equal([CanaryType], TreeKillCallers(BuiltAssemblyPath("Workbench.Tests")).Select(caller => caller.Owner).Distinct());
        Assert.Equal([ProcessTreeType], TreeKillCallers(BuiltAssemblyPath("Workbench.Core")).Select(caller => caller.Owner).Distinct());
    }

    /// <summary>Every method whose IL calls, or takes the address of, <c>System.Diagnostics.Process::Kill(Boolean)</c>, with its outermost type.</summary>
    internal static List<(string Owner, string Method)> TreeKillCallers(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();

        var found = new List<(string, string)>();
        foreach (var typeHandle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(typeHandle);
            foreach (var methodHandle in type.GetMethods())
            {
                var method = metadata.GetMethodDefinition(methodHandle);
                if (method.RelativeVirtualAddress == 0)
                {
                    continue;
                }

                var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
                if (il is not null && CallsTreeKill(metadata, il))
                {
                    found.Add((OwnerName(metadata, typeHandle), TypeName(metadata, typeHandle) + "::" + metadata.GetString(method.Name)));
                }
            }
        }

        return found;
    }

    private static bool CallsTreeKill(MetadataReader metadata, byte[] il)
    {
        var position = 0;
        while (position < il.Length)
        {
            short value = il[position++];
            if (value == 0xFE)
            {
                value = unchecked((short)(0xFE00 | il[position++]));
            }

            var opCode = OpCodesByValue[value];
            if (opCode.OperandType is OperandType.InlineMethod or OperandType.InlineTok
                && IsTreeKill(metadata, BitConverter.ToInt32(il, position)))
            {
                return true;
            }

            position += OperandSize(opCode, il, position);
        }

        return false;
    }

    private static bool IsTreeKill(MetadataReader metadata, int token)
    {
        var handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind == HandleKind.MethodSpecification)
        {
            handle = metadata.GetMethodSpecification((MethodSpecificationHandle)handle).Method;
        }

        if (handle.Kind != HandleKind.MemberReference)
        {
            return false;
        }

        var member = metadata.GetMemberReference((MemberReferenceHandle)handle);
        if (member.Parent.Kind != HandleKind.TypeReference
            || !metadata.StringComparer.Equals(member.Name, "Kill"))
        {
            return false;
        }

        var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (!metadata.StringComparer.Equals(parent.Namespace, "System.Diagnostics") || !metadata.StringComparer.Equals(parent.Name, "Process"))
        {
            return false;
        }

        var signature = metadata.GetBlobReader(member.Signature);
        var header = signature.ReadSignatureHeader();
        if (header.Kind != SignatureKind.Method)
        {
            return false;
        }

        if (header.IsGeneric)
        {
            _ = signature.ReadCompressedInteger();
        }

        var parameters = signature.ReadCompressedInteger();
        _ = signature.ReadSignatureTypeCode();
        return parameters == 1 && signature.ReadSignatureTypeCode() == SignatureTypeCode.Boolean;
    }

    private static string OwnerName(MetadataReader metadata, TypeDefinitionHandle handle)
    {
        while (metadata.GetTypeDefinition(handle).GetDeclaringType() is { IsNil: false } outer)
        {
            handle = outer;
        }

        return TypeName(metadata, handle);
    }

    private static string TypeName(MetadataReader metadata, TypeDefinitionHandle handle)
    {
        var type = metadata.GetTypeDefinition(handle);
        var name = metadata.GetString(type.Name);
        if (type.GetDeclaringType() is { IsNil: false } outer)
        {
            return TypeName(metadata, outer) + "+" + name;
        }

        var ns = metadata.GetString(type.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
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

    private static List<string> ProductProjectNames() => ProjectNamesUnder("src");

    private static List<string> TestProjectNames() => ProjectNamesUnder("tests");

    /// <summary>Each folder directly under <paramref name="folder"/> that holds a project file of its own name.</summary>
    private static List<string> ProjectNamesUnder(string folder) =>
        Directory.EnumerateDirectories(RepositoryLayout.PathOf(folder))
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(name => File.Exists(RepositoryLayout.PathOf(folder, name, name + ".csproj")))
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// A project's built assembly (by project name) in this configuration and target framework: products through
    /// <see cref="BuildLayout"/>, test projects in their own <c>bin/&lt;Configuration&gt;/&lt;tfm&gt;</c>,
    /// under the runtime identifier when the project builds for one.
    /// </summary>
    private static string BuiltAssemblyPath(string assemblyName)
    {
        if (File.Exists(RepositoryLayout.PathOf("src", assemblyName, assemblyName + ".csproj")))
        {
            return Path.Combine(BuildLayout.ProductOutputDirectory(assemblyName), assemblyName + ".dll");
        }

        // A test project may set its own AssemblyName (the fake squad's is "squad").
        var project = XDocument.Load(RepositoryLayout.PathOf("tests", assemblyName, assemblyName + ".csproj"));
        var fileName = (project.Descendants("AssemblyName").SingleOrDefault()?.Value ?? assemblyName) + ".dll";
        var output = RepositoryLayout.PathOf("tests", assemblyName, "bin", BuildLayout.Configuration, BuildLayout.TargetFramework);
        var withRid = Path.Combine(output, BuildLayout.RuntimeIdentifier, fileName);
        return File.Exists(withRid) ? withRid : Path.Combine(output, fileName);
    }
}

/// <summary>
/// The scan's positive control: it calls <see cref="Process.Kill(bool)"/> so the call is in this
/// assembly's IL, and is never called. Top level, so the scan attributes it to itself and not to
/// <see cref="TreeKillTests"/>.
/// </summary>
internal static class TreeKillCanary
{
    public static void NeverCalled(Process process) => process.Kill(entireProcessTree: true);
}
