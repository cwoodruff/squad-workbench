using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using Workbench.Core.Runtime;

namespace Workbench.Tests.Architecture;

/// <summary>
/// The runtime SDK rules of <see cref="ProjectDependencyTests"/>, proved on what the build
/// produced rather than on the text that produced it. Whatever MSBuild indirection put a file or
/// a global using into a compilation, it shows up here.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>Workbench.Cli, Workbench.App and this test assembly reference no SDK
/// assembly. Read from each built file's metadata, so it holds after WB-024 when Core carries the
/// SDK and every project that references Core can see it transitively.</description></item>
/// <item><description>Core's compile set, read from the source documents of its portable PDB,
/// is only files under <c>src/Workbench.Core</c> (with the build's generated files in
/// <c>obj/</c> allowed by name), and no compiled file outside
/// <c>src/Workbench.Core/Runtime/Copilot</c> names an SDK namespace. Each document's text is
/// checked against the SHA-256 the compiler recorded, so the scan reads exactly what was
/// compiled.</description></item>
/// </list>
/// The tests read the assemblies built for the configuration they run under, so build the
/// solution first (CI does). A missing or stale assembly or PDB fails the test.
/// </remarks>
public sealed partial class ProjectDependencyTests
{
    private const string TestsAssemblyName = "Workbench.Tests";

    /// <summary>The hash algorithm id the compiler writes for SHA-256 document checksums.</summary>
    private static readonly Guid Sha256DocumentHash = new("8829d00f-11b8-4213-878b-770e8597ac16");

    /// <summary>The custom debug information kind of a source embedded in a portable PDB.</summary>
    private static readonly Guid EmbeddedSourceKind = new("0e8a571b-6926-466e-b4ad-8ab04611f5fe");

    /// <summary>
    /// Files the build generates into Core's <c>obj/</c> folder and compiles. Anything else in
    /// <c>obj/</c> or <c>bin/</c> is a violation. A source generator added to Core later must be
    /// named here explicitly.
    /// </summary>
    private static readonly string[] GeneratedBuildFileSuffixes =
        [".AssemblyInfo.cs", ".GlobalUsings.g.cs", ".AssemblyAttributes.cs"];

    public static TheoryData<string> AssembliesWithoutSdk => ["Workbench.Cli", "Workbench.App", TestsAssemblyName];

    private static string CoreDirectory => RepositoryLayout.PathOf("src", CoreProjectName);

    // ---- Built assemblies -----------------------------------------------------------------

    [Theory]
    [MemberData(nameof(AssembliesWithoutSdk))]
    public void BuiltAssemblyReferencesNoSdkAssembly(string assemblyName)
    {
        var path = BuiltAssemblyPath(assemblyName);

        Assert.True(File.Exists(path), $"{path} is missing: build Workbench.sln for this configuration first.");
        if (assemblyName != TestsAssemblyName)
        {
            AssertBuiltAfterSources(path, RepositoryLayout.PathOf("src", assemblyName));
        }

        var references = AssemblyReferenceNames(path);

        // The read works: every net10.0 assembly references System.Runtime.
        Assert.Contains("System.Runtime", references);

        var violations = references.Where(IsSdkName).ToList();
        Assert.True(
            violations.Count == 0,
            $"{assemblyName}.dll references runtime SDK assemblies (only Core's adapter may): " + string.Join(", ", violations));
    }

    /// <summary>
    /// Shows the metadata read sees package assemblies, so the SDK check cannot pass only
    /// because it reads nothing: xUnit stands in for an SDK in this test assembly.
    /// </summary>
    [Fact]
    public void AssemblyReferenceReadSeesPackageAssemblies()
    {
        var references = AssemblyReferenceNames(BuiltAssemblyPath(TestsAssemblyName));

        Assert.Contains(references, name => name.StartsWith("xunit", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(CoreProjectName, references);
        Assert.Contains("System.Reflection.Metadata", AssemblyReferenceNames(BuiltAssemblyPath(TestsAssemblyName)));
    }

    [Fact]
    public void BuiltAssemblyPathsPointAtThisConfiguration()
    {
        var tests = BuiltAssemblyPath(TestsAssemblyName);

        Assert.Equal(typeof(ProjectDependencyTests).Assembly.Location, tests);
        Assert.True(File.Exists(BuiltAssemblyPath("Workbench.Cli")));
        Assert.True(File.Exists(BuiltAssemblyPath("Workbench.App")));
    }

    // ---- Core's compile set ---------------------------------------------------------------

    [Fact]
    public void CoreCompilesOnlyItsOwnSourcesAndOnlyTheAdapterNamesTheSdk()
    {
        var documents = CompiledDocuments(typeof(ISessionRuntime).Assembly.Location);

        // The read works: Core's own sources are in the compile set, with their text.
        var map = documents.SingleOrDefault(document =>
            document.Path == Path.Combine(CoreDirectory, "Runtime", "RuntimeEventMap.cs"));
        Assert.NotNull(map);
        Assert.Contains("class RuntimeEventMap", map.Text, StringComparison.Ordinal);

        var violations = CompileSetViolations(documents, CoreDirectory, AdapterFolder);

        Assert.True(
            violations.Count == 0,
            "Workbench.Core compiles files from outside src/Workbench.Core, or files outside its adapter name the SDK: "
            + string.Join(", ", violations));
    }

    /// <summary>
    /// Kane's m1a, m1b and m5 shapes as compile-set documents: a file compiled from
    /// <c>tests/</c>, a generated global using of the SDK, SDK text in Core outside the adapter,
    /// an unexpected file in <c>obj/</c>, and a document whose text no longer matches its hash.
    /// </summary>
    [Fact]
    public void CompileSetCheckFlagsOutsideFilesAndSdkTextOutsideTheAdapter()
    {
        var obj = Path.Combine(CoreDirectory, "obj", "Release", "net10.0");
        CompiledDocument[] documents =
        [
            new(RepositoryLayout.PathOf("tests", "Leak", "OutsideLeak.cs"), "namespace Workbench.Core.Runtime.Copilot;", null),
            new(Path.Combine(obj, "Workbench.Core.GlobalUsings.g.cs"), "global using global::GitHub.Copilot;", null),
            new(Path.Combine(CoreDirectory, "Approvals", "BodyLeak.cs"), "typeof(Squad.Agents.AI.SquadAgent)", null),
            new(Path.Combine(obj, "Leak.cs"), "namespace Workbench.Core;", null),
            new(Path.Combine(CoreDirectory, "bin", "Leak.cs"), "namespace Workbench.Core;", null),
            new(Path.Combine(CoreDirectory, "Runtime", "Changed.cs"), null, "text differs from what was compiled"),
            new("Some.Generator/Some.Generator.Gen/Leak.g.cs", "namespace Workbench.Core;", null),

            // Allowed.
            new(Path.Combine(AdapterFolder, "CopilotSessionRuntime.cs"), "using GitHub.Copilot.SDK;", null),
            new(Path.Combine(obj, "Workbench.Core.AssemblyInfo.cs"), "[assembly: System.Reflection.AssemblyTitle(\"x\")]", null),
            new(Path.Combine(CoreDirectory, "Runtime", "Clean.cs"), "namespace Workbench.Core.Runtime;", null),
        ];

        var flagged = CompileSetViolations(documents, CoreDirectory, AdapterFolder)
            .Select(violation => violation.Split(": ", 2)[0])
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(documents.Take(7).Select(document => document.Path).ToHashSet(StringComparer.Ordinal), flagged);
    }

    /// <summary>
    /// The PDB read on real output: this test assembly's compile set is all under
    /// <c>tests/</c>, so checked as if it were Core every source is outside, and its texts are
    /// read and verified against their hashes.
    /// </summary>
    [Fact]
    public void CompileSetCheckOnRealPdbFlagsFilesOutsideCore()
    {
        var documents = CompiledDocuments(BuiltAssemblyPath(TestsAssemblyName));
        var thisFile = RepositoryLayout.PathOf("tests", "Workbench.Tests", "Architecture", "ProjectDependencyTests.CompiledOutput.cs");

        var self = Assert.Single(documents, document => document.Path == thisFile);
        Assert.Null(self.Problem);
        Assert.Contains("CompileSetCheckOnRealPdbFlagsFilesOutsideCore", self.Text, StringComparison.Ordinal);

        var violations = CompileSetViolations(documents, CoreDirectory, AdapterFolder);
        Assert.Contains(violations, violation => violation.StartsWith(thisFile + ": ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/_/src/Workbench.Core/Runtime/RuntimeEventMap.cs", true)]
    [InlineData("/_/tests/Leak/OutsideLeak.cs", false)]
    [InlineData("/_1/content/Leak.cs", false)]
    [InlineData("Some.Generator/Some.Generator.Gen/Leak.g.cs", false)]
    public void DeterministicDocumentPathsMapToTheRepository(string documentName, bool inCore)
    {
        var path = MapDocumentPath(documentName);

        Assert.Equal(inCore, IsUnder(path, CoreDirectory));
        if (inCore)
        {
            Assert.Equal(Path.Combine(CoreDirectory, "Runtime", "RuntimeEventMap.cs"), path);
        }
    }

    [Fact]
    public void EmbeddedSourcesDecodeBothFormats()
    {
        var text = "namespace Workbench.Core;"u8.ToArray();

        byte[] plain = [0, 0, 0, 0, .. text];
        Assert.Equal(text, DecodeEmbeddedSource(plain));

        using var compressed = new MemoryStream();
        compressed.Write(BitConverter.GetBytes(text.Length));
        using (var deflate = new DeflateStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(text);
        }

        Assert.Equal(text, DecodeEmbeddedSource(compressed.ToArray()));
    }

    // ---- Helpers --------------------------------------------------------------------------

    /// <summary>One source document of a compilation, as its portable PDB records it.</summary>
    /// <param name="Path">The full path, mapped back from a deterministic <c>/_/</c> path.</param>
    /// <param name="Text">The text that was compiled, or null when it could not be verified.</param>
    /// <param name="Problem">Why the text could not be verified, or null.</param>
    private sealed record CompiledDocument(string Path, string? Text, string? Problem);

    /// <summary>
    /// The built assembly for <paramref name="assemblyName"/> in the configuration and target
    /// framework this test assembly was built for (<c>bin/&lt;Configuration&gt;/&lt;tfm&gt;</c>).
    /// </summary>
    private static string BuiltAssemblyPath(string assemblyName)
    {
        var testsOutput = Path.GetDirectoryName(typeof(ProjectDependencyTests).Assembly.Location)!;
        if (assemblyName == TestsAssemblyName)
        {
            return Path.Combine(testsOutput, assemblyName + ".dll");
        }

        var targetFramework = Path.GetFileName(testsOutput);
        var configuration = Path.GetFileName(Path.GetDirectoryName(testsOutput)!);
        return RepositoryLayout.PathOf("src", assemblyName, "bin", configuration, targetFramework, assemblyName + ".dll");
    }

    /// <summary>Fails when a source or project file of the project is newer than its built assembly.</summary>
    private static void AssertBuiltAfterSources(string assemblyPath, string projectDirectory)
    {
        var built = File.GetLastWriteTimeUtc(assemblyPath);
        var newer = Directory.EnumerateFiles(projectDirectory, "*", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Where(path => File.GetLastWriteTimeUtc(path) > built)
            .Select(path => Path.GetRelativePath(RepositoryLayout.Root, path))
            .ToList();

        Assert.True(
            newer.Count == 0,
            $"{Path.GetFileName(assemblyPath)} is older than {string.Join(", ", newer)}: rebuild Workbench.sln first.");
    }

    /// <summary>The names of the assemblies a built file references, read from its metadata without loading it.</summary>
    private static List<string> AssemblyReferenceNames(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        return metadata.AssemblyReferences
            .Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))
            .ToList();
    }

    /// <summary>
    /// The source documents of the assembly at <paramref name="assemblyPath"/>, from the portable
    /// PDB beside it. The PDB must be the one the assembly was built with (same PDB id). Each
    /// document's text is the source embedded in the PDB, or the file on disk when its SHA-256
    /// matches the checksum the compiler recorded.
    /// </summary>
    private static List<CompiledDocument> CompiledDocuments(string assemblyPath)
    {
        var pdbPath = Path.ChangeExtension(assemblyPath, ".pdb");
        Assert.True(File.Exists(pdbPath), $"{pdbPath} is missing: Directory.Build.props must keep DebugType portable.");

        Guid expectedId;
        using (var assemblyStream = File.OpenRead(assemblyPath))
        using (var pe = new PEReader(assemblyStream))
        {
            var codeView = Assert.Single(pe.ReadDebugDirectory(), entry => entry.Type == DebugDirectoryEntryType.CodeView);
            expectedId = pe.ReadCodeViewDebugDirectoryData(codeView).Guid;
        }

        using var pdbStream = File.OpenRead(pdbPath);
        using var provider = MetadataReaderProvider.FromPortablePdbStream(pdbStream);
        var pdb = provider.GetMetadataReader();

        var header = pdb.DebugMetadataHeader ?? throw new InvalidOperationException($"{pdbPath} is not a portable PDB.");
        Assert.True(
            new Guid(header.Id.AsSpan()[..16]) == expectedId,
            $"{pdbPath} does not belong to {assemblyPath}: rebuild Workbench.sln first.");

        var embedded = new Dictionary<DocumentHandle, byte[]>();
        foreach (var handle in pdb.CustomDebugInformation)
        {
            var information = pdb.GetCustomDebugInformation(handle);
            if (information.Parent.Kind == HandleKind.Document && pdb.GetGuid(information.Kind) == EmbeddedSourceKind)
            {
                embedded[(DocumentHandle)information.Parent] = DecodeEmbeddedSource(pdb.GetBlobBytes(information.Value));
            }
        }

        var documents = new List<CompiledDocument>();
        foreach (var handle in pdb.Documents)
        {
            var document = pdb.GetDocument(handle);
            var path = MapDocumentPath(pdb.GetString(document.Name));

            if (embedded.TryGetValue(handle, out var source))
            {
                documents.Add(new(path, Encoding.UTF8.GetString(source), null));
                continue;
            }

            if (!File.Exists(path))
            {
                documents.Add(new(path, null, "not on disk and not embedded"));
                continue;
            }

            if (document.HashAlgorithm.IsNil || pdb.GetGuid(document.HashAlgorithm) != Sha256DocumentHash)
            {
                documents.Add(new(path, null, "no SHA-256 checksum"));
                continue;
            }

            var content = File.ReadAllBytes(path);
            documents.Add(SHA256.HashData(content).AsSpan().SequenceEqual(pdb.GetBlobBytes(document.Hash))
                ? new(path, Encoding.UTF8.GetString(content), null)
                : new(path, null, "text differs from what was compiled"));
        }

        return documents;
    }

    /// <summary>
    /// A PDB document name as a full path. A deterministic build (ContinuousIntegrationBuild)
    /// writes the repository root as <c>/_/</c>; any other <c>/_N/</c> root or relative name
    /// (source generator output) is left as it is and so is never under the repository.
    /// </summary>
    private static string MapDocumentPath(string documentName)
    {
        if (documentName.StartsWith("/_/", StringComparison.Ordinal))
        {
            var relative = documentName[3..].Replace('/', Path.DirectorySeparatorChar);
            return Path.GetFullPath(Path.Combine(RepositoryLayout.Root, relative));
        }

        return Path.IsPathRooted(documentName) && !documentName.StartsWith("/_", StringComparison.Ordinal)
            ? Path.GetFullPath(documentName)
            : documentName;
    }

    /// <summary>An embedded source blob: an int32 format (0 = stored, else the inflated size), then the bytes.</summary>
    private static byte[] DecodeEmbeddedSource(byte[] blob)
    {
        var format = BitConverter.ToInt32(blob, 0);
        if (format == 0)
        {
            return blob[4..];
        }

        using var deflate = new DeflateStream(new MemoryStream(blob, 4, blob.Length - 4), CompressionMode.Decompress);
        using var inflated = new MemoryStream(format);
        deflate.CopyTo(inflated);
        return inflated.ToArray();
    }

    /// <summary>
    /// Compile-set rules for Core: every document is under <paramref name="coreDirectory"/>;
    /// in its <c>bin/</c> or <c>obj/</c> only the build's generated files are allowed; every
    /// document's text was verified; and no document outside <paramref name="adapterFolder"/>
    /// names an SDK namespace. Each violation starts with the document path and ": ".
    /// </summary>
    private static List<string> CompileSetViolations(
        IEnumerable<CompiledDocument> documents, string coreDirectory, string adapterFolder)
    {
        var violations = new List<string>();
        foreach (var document in documents)
        {
            if (!IsUnder(document.Path, coreDirectory))
            {
                violations.Add($"{document.Path}: outside src/Workbench.Core");
                continue;
            }

            var firstSegment = Path.GetRelativePath(coreDirectory, document.Path).Split(Path.DirectorySeparatorChar)[0];
            if (firstSegment is "bin" or "obj"
                && (firstSegment == "bin" || !GeneratedBuildFileSuffixes.Any(suffix =>
                    document.Path.EndsWith(suffix, StringComparison.Ordinal))))
            {
                violations.Add($"{document.Path}: not a generated build file");
                continue;
            }

            if (document.Problem is { } problem)
            {
                violations.Add($"{document.Path}: {problem}");
                continue;
            }

            if (!IsUnder(document.Path, adapterFolder) && SdkNamespaceReference().IsMatch(document.Text ?? string.Empty))
            {
                violations.Add($"{document.Path}: names an SDK namespace outside the adapter");
            }
        }

        return violations;
    }
}
