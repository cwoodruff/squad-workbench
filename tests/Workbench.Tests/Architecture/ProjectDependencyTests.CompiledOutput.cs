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
/// is only files under <c>src/Workbench.Core</c>, and no compiled file outside
/// <c>src/Workbench.Core/Runtime/Copilot</c> names an SDK namespace. In <c>obj/</c> only two
/// kinds of file are allowed, both under this build's <c>obj/&lt;Configuration&gt;/&lt;tfm&gt;/</c>:
/// the build's generated files, by name and directly in that folder, and the output of the three
/// source generators in <see cref="AllowedSourceGenerators"/> (Regex, System.Text.Json and
/// Microsoft.Extensions.Logging, WB-012c), by their exact generator path segments. Each of those
/// generators is bound to its real analyzer assembly (ProjectDependencyTests.Analyzers.cs), so a
/// spoofed name is not enough. Nothing in <c>bin/</c> is allowed. Each document's text, embedded or on disk, is checked against the
/// SHA-256 the compiler recorded, so the scan reads exactly what was compiled, generated output
/// included.</description></item>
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
    /// Name suffixes of the files the build generates directly into Core's
    /// <c>obj/&lt;Configuration&gt;/&lt;tfm&gt;/</c> folder and compiles; admitted only there
    /// (<see cref="IsGeneratedBuildFile"/>). Anything else in <c>obj/</c> or <c>bin/</c> is a
    /// violation, except the output of <see cref="AllowedSourceGenerators"/>.
    /// </summary>
    private static readonly string[] GeneratedBuildFileSuffixes =
        [".AssemblyInfo.cs", ".GlobalUsings.g.cs", ".AssemblyAttributes.cs"];

    /// <summary>
    /// The only source generators whose output Core may compile (WB-012c, issue #140), as the
    /// generator assembly name and the generator's full type name. The compiler names each
    /// generated document <c>&lt;output dir&gt;/&lt;generator assembly&gt;/&lt;generator type&gt;/&lt;hint
    /// name&gt;</c>, and Core's output dir is <c>obj/&lt;Configuration&gt;/&lt;tfm&gt;</c>. None of the
    /// three is a new dependency under working agreement 9. Their output still gets the checksum
    /// check and the SDK-namespace scan. Any other generator is a violation. The names alone prove
    /// nothing: <see cref="KnownGeneratorAnalyzers"/> binds each to its source, and
    /// <see cref="PinnedGeneratorAnalyzers"/> to reviewed bytes (a SHA-256 per reviewed distribution).
    /// </summary>
    private static readonly (string Assembly, string Type)[] AllowedSourceGenerators =
    [
        // [GeneratedRegex]. Ships in the targeting pack (Microsoft.NETCore.App.Ref, analyzers/dotnet/cs).
        ("System.Text.RegularExpressions.Generator", "System.Text.RegularExpressions.Generator.RegexGenerator"),

        // JsonSerializerContext subclasses. Ships in the targeting pack (Microsoft.NETCore.App.Ref, analyzers/dotnet/cs).
        ("System.Text.Json.SourceGeneration", "System.Text.Json.SourceGeneration.JsonSourceGenerator"),

        // [LoggerMessage]. Ships in the Microsoft.Extensions.Logging.Abstractions package (analyzers/dotnet/roslyn4.x/cs),
        // which WB-020 and WB-021 add to Core under the 2.17 Hosting row.
        ("Microsoft.Extensions.Logging.Generators", "Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator"),
    ];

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
        var obj = Path.Combine(CoreDirectory, "obj", BuildConfiguration, BuildTargetFramework);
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

    /// <summary>
    /// WB-012c: generated documents of exactly the three allowed generators pass, and only at
    /// <c>obj/&lt;Configuration&gt;/&lt;tfm&gt;/&lt;assembly&gt;/&lt;type&gt;/&lt;hint&gt;.cs</c>. An unknown
    /// generator, a near miss on either segment, a file name that imitates a generator path, an
    /// allowed path at another depth or under <c>bin/</c> all still fail. An allowed generator's
    /// document still fails the SDK-namespace scan and the checksum check.
    /// </summary>
    [Fact]
    public void CompileSetCheckAdmitsOnlyTheAllowedSourceGenerators()
    {
        var obj = Path.Combine(CoreDirectory, "obj", BuildConfiguration, BuildTargetFramework);
        var otherConfiguration = BuildConfiguration == "Release" ? "Debug" : "Release";
        const string Regex = "System.Text.RegularExpressions.Generator";
        const string RegexType = "System.Text.RegularExpressions.Generator.RegexGenerator";
        const string Json = "System.Text.Json.SourceGeneration";
        const string JsonType = "System.Text.Json.SourceGeneration.JsonSourceGenerator";
        const string Logging = "Microsoft.Extensions.Logging.Generators";
        const string LoggingType = "Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator";
        const string Clean = "namespace Workbench.Core;";
        const string NotGenerated = "not a generated build file";

        (CompiledDocument Document, string? Violation)[] cases =
        [
            // Allowed: one document per generator.
            (new(Path.Combine(obj, Regex, RegexType, "RegexGenerator.g.cs"), Clean, null), null),
            (new(Path.Combine(obj, Json, JsonType, "SettingsJsonContext.g.cs"), Clean, null), null),
            (new(Path.Combine(obj, Logging, LoggingType, "LoggerMessage.g.cs"), Clean, null), null),

            // Positive control: an unknown generator.
            (new(Path.Combine(obj, "Some.Generator", "Some.Generator.Gen", "Leak.g.cs"), Clean, null), NotGenerated),

            // Near misses on the generator segments.
            (new(Path.Combine(obj, Json, "Evil.Generator", "Leak.g.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(obj, Logging, RegexType, "Leak.g.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(obj, "Evil", JsonType, "Leak.g.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(obj, Json.ToUpperInvariant(), JsonType, "Leak.g.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(obj, Regex, RegexType, "RegexGenerator.g.txt"), Clean, null), NotGenerated),

            // File names that only imitate a generator path.
            (new(Path.Combine(obj, $"{Regex}.{RegexType}.RegexGenerator.g.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(obj, $"{Json}_{JsonType}_Leak.g.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(obj, Regex, $"{RegexType}.Leak.g.cs"), Clean, null), NotGenerated),

            // An allowed generator path at another depth, or under bin/.
            (new(Path.Combine(obj, "Leak", Regex, RegexType, "Leak.g.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(CoreDirectory, "obj", Regex, RegexType, "Leak.g.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(CoreDirectory, "bin", "Release", "net10.0", Regex, RegexType, "Leak.g.cs"), Clean, null), NotGenerated),

            // Only this build's configuration and target framework (Bishop, PR #145).
            (new(Path.Combine(CoreDirectory, "obj", otherConfiguration, BuildTargetFramework, Regex, RegexType, "Leak.g.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(CoreDirectory, "obj", BuildConfiguration, "net9.0", Json, JsonType, "Leak.g.cs"), Clean, null), NotGenerated),

            // Allowed generators keep every other rule.
            (new(Path.Combine(obj, Json, JsonType, "Sdk.g.cs"), "using GitHub.Copilot.SDK;", null), "names an SDK namespace outside the adapter"),
            (new(Path.Combine(obj, Logging, LoggingType, "Sdk.g.cs"), "typeof(Squad.Agents.AI.SquadAgent)", null), "names an SDK namespace outside the adapter"),
            (new(Path.Combine(obj, Regex, RegexType, "Changed.g.cs"), null, "text differs from what was compiled"), "text differs from what was compiled"),
            (new(Path.Combine(obj, Logging, LoggingType, "Unverified.g.cs"), null, "no SHA-256 checksum"), "no SHA-256 checksum"),
        ];

        var violations = CompileSetViolations(cases.Select(item => item.Document), CoreDirectory, AdapterFolder)
            .Select(violation => violation.Split(": ", 2))
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);

        var expected = cases
            .Where(item => item.Violation is not null)
            .ToDictionary(item => item.Document.Path, item => item.Violation!, StringComparer.Ordinal);

        Assert.Equal(expected, violations);
    }

    /// <summary>
    /// The build's own generated files are admitted by name only where the build writes them,
    /// directly in <c>obj/&lt;Configuration&gt;/&lt;tfm&gt;/</c> of this build (Ripley and Bishop, PR #145).
    /// An unknown generator whose hint name ends in a build-file suffix, a build-file name at any
    /// other depth, and another configuration or target framework all fail.
    /// </summary>
    [Fact]
    public void CompileSetCheckAdmitsBuildFilesOnlyWhereTheBuildWritesThem()
    {
        var obj = Path.Combine(CoreDirectory, "obj", BuildConfiguration, BuildTargetFramework);
        var otherConfiguration = BuildConfiguration == "Release" ? "Debug" : "Release";
        var unknownGenerator = Path.Combine(obj, "Some.Generator", "Some.Generator.Gen");
        const string Clean = "namespace Workbench.Core;";
        const string NotGenerated = "not a generated build file";

        (CompiledDocument Document, string? Violation)[] cases =
        [
            // Allowed: the files the build writes, where it writes them.
            (new(Path.Combine(obj, "Workbench.Core.AssemblyInfo.cs"), Clean, null), null),
            (new(Path.Combine(obj, "Workbench.Core.GlobalUsings.g.cs"), Clean, null), null),
            (new(Path.Combine(obj, ".NETCoreApp,Version=v10.0.AssemblyAttributes.cs"), Clean, null), null),

            // Positive controls: an unknown generator whose hint name ends in each suffix.
            (new(Path.Combine(unknownGenerator, "Foo.AssemblyInfo.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(unknownGenerator, "Foo.GlobalUsings.g.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(unknownGenerator, "Foo.AssemblyAttributes.cs"), Clean, null), NotGenerated),

            // A build-file name at another depth.
            (new(Path.Combine(obj, "Nested", "Foo.AssemblyInfo.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(CoreDirectory, "obj", "Foo.GlobalUsings.g.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(CoreDirectory, "obj", BuildConfiguration, "Foo.AssemblyAttributes.cs"), Clean, null), NotGenerated),

            // Another configuration or target framework.
            (new(Path.Combine(CoreDirectory, "obj", otherConfiguration, BuildTargetFramework, "Workbench.Core.AssemblyInfo.cs"), Clean, null), NotGenerated),
            (new(Path.Combine(CoreDirectory, "obj", BuildConfiguration, "net9.0", "Workbench.Core.GlobalUsings.g.cs"), Clean, null), NotGenerated),
        ];

        var violations = CompileSetViolations(cases.Select(item => item.Document), CoreDirectory, AdapterFolder)
            .Select(violation => violation.Split(": ", 2))
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);

        var expected = cases
            .Where(item => item.Violation is not null)
            .ToDictionary(item => item.Document.Path, item => item.Violation!, StringComparer.Ordinal);

        Assert.Equal(expected, violations);
    }

    /// <summary>
    /// WB-012c on real compiler output: this test assembly runs all three allowed generators, the
    /// Regex generator (<c>[GeneratedRegex]</c>), the System.Text.Json generator
    /// (<see cref="SourceGeneratorFixtureJsonContext"/>) and the logging generator
    /// (<see cref="SourceGeneratorFixtureLog"/>, from Logging.Abstractions, which reaches this
    /// project through Core). Their documents are in the PDB under
    /// <c>obj/&lt;Configuration&gt;/&lt;tfm&gt;/&lt;rid&gt;/&lt;assembly&gt;/&lt;type&gt;/</c>, embedded, with text
    /// that matches the recorded SHA-256. Moved under Core's folder, the guard admits them.
    /// </summary>
    [Fact]
    public void CompileSetCheckAdmitsRealGeneratorOutput()
    {
        Assert.Contains(
            "\"Name\":\"fixture\"",
            System.Text.Json.JsonSerializer.Serialize(
                new SourceGeneratorFixture("fixture"), SourceGeneratorFixtureJsonContext.Default.SourceGeneratorFixture),
            StringComparison.Ordinal);
        SourceGeneratorFixtureLog.Fixture(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, "fixture");

        var testsDirectory = RepositoryLayout.PathOf("tests", TestsAssemblyName);
        var documents = CompiledDocuments(BuiltAssemblyPath(TestsAssemblyName));

        foreach (var (assembly, type) in AllowedSourceGenerators)
        {
            var generated = documents
                .Where(document => IsUnder(document.Path, testsDirectory))
                .Where(document => Path.GetRelativePath(testsDirectory, document.Path).Split(Path.DirectorySeparatorChar) is
                    ["obj", _, _, var rid, var segment4, var segment5, _] && rid == BuildLayout.RuntimeIdentifier && segment4 == assembly && segment5 == type)
                .ToList();

            Assert.True(generated.Count > 0, $"No {assembly} document in {TestsAssemblyName}.pdb: the generator path shape changed.");
            Assert.All(generated, document => Assert.Null(document.Problem));

            var relocated = generated
                .Select(document => document with { Path = OnCore(testsDirectory, document.Path) })
                .ToList();

            Assert.Empty(CompileSetViolations(relocated, CoreDirectory, AdapterFolder));
        }
    }

    /// <summary>
    /// A document of the test project's build, as the same document would be in Core's: Core is not
    /// RID-specific, so the one <c>&lt;rid&gt;</c> segment after <c>obj/&lt;Configuration&gt;/&lt;tfm&gt;</c>
    /// is dropped, after checking that it is this build's.
    /// </summary>
    private static string OnCore(string testsDirectory, string path)
    {
        var segments = Path.GetRelativePath(testsDirectory, path).Split(Path.DirectorySeparatorChar);
        Assert.True(
            segments is ["obj", _, _, _, _, ..] && segments[3] == BuildLayout.RuntimeIdentifier,
            $"{path}: not under obj/<configuration>/<tfm>/{BuildLayout.RuntimeIdentifier}.");
        return Path.Combine(CoreDirectory, Path.Combine([.. segments[..3], .. segments[4..]]));
    }

    /// <summary>
    /// The checksum check applies to embedded sources (every generator's output) exactly as to
    /// files on disk: changed text, or a missing or non-SHA-256 checksum, leaves no text to scan.
    /// </summary>
    [Fact]
    public void ChecksumCheckRejectsChangedTextAndOtherAlgorithms()
    {
        var content = "namespace Workbench.Core;"u8.ToArray();
        var hash = SHA256.HashData(content);
        var sha1 = new Guid("ff1816ec-aa5e-4d10-87f7-6f4963833460");

        Assert.Equal(new CompiledDocument("x.g.cs", "namespace Workbench.Core;", null), VerifiedDocument("x.g.cs", content, Sha256DocumentHash, hash));
        Assert.Equal("text differs from what was compiled", VerifiedDocument("x.g.cs", [.. content, (byte)' '], Sha256DocumentHash, hash).Problem);
        Assert.Equal("no SHA-256 checksum", VerifiedDocument("x.g.cs", content, sha1, hash).Problem);
        Assert.Equal("no SHA-256 checksum", VerifiedDocument("x.g.cs", content, Guid.Empty, hash).Problem);
    }

    /// <summary>
    /// The checksum check on a real embedded generator document: a copy of this test assembly's
    /// PDB with one byte of the Regex generator document's recorded SHA-256 changed reports that
    /// document as changed text, and the guard flags it even at an allowed generator path.
    /// </summary>
    [Fact]
    public void ChecksumCheckFlagsChangedGeneratorOutputInARealPdb()
    {
        var assembly = BuiltAssemblyPath(TestsAssemblyName);
        var pdbBytes = File.ReadAllBytes(Path.ChangeExtension(assembly, ".pdb"));

        string documentName;
        byte[] recordedHash;
        using (var provider = MetadataReaderProvider.FromPortablePdbImage(System.Collections.Immutable.ImmutableArray.Create(pdbBytes)))
        {
            var pdb = provider.GetMetadataReader();
            var handle = pdb.Documents.Single(handle =>
                pdb.GetString(pdb.GetDocument(handle).Name).EndsWith("/System.Text.RegularExpressions.Generator.RegexGenerator/RegexGenerator.g.cs", StringComparison.Ordinal));
            documentName = pdb.GetString(pdb.GetDocument(handle).Name);
            recordedHash = pdb.GetBlobBytes(pdb.GetDocument(handle).Hash);
        }

        var offset = pdbBytes.AsSpan().IndexOf(recordedHash);
        Assert.True(offset >= 0 && pdbBytes.AsSpan(offset + 1).IndexOf(recordedHash) < 0, "The recorded hash is not unique in the PDB.");
        pdbBytes[offset] ^= 0xFF;

        var directory = Directory.CreateTempSubdirectory("wb012c-");
        try
        {
            var copy = Path.Combine(directory.FullName, TestsAssemblyName + ".dll");
            File.Copy(assembly, copy);
            File.WriteAllBytes(Path.ChangeExtension(copy, ".pdb"), pdbBytes);

            var path = MapDocumentPath(documentName);
            var changed = Assert.Single(CompiledDocuments(copy), document => document.Path == path);
            Assert.Null(changed.Text);
            Assert.Equal("text differs from what was compiled", changed.Problem);

            var testsDirectory = RepositoryLayout.PathOf("tests", TestsAssemblyName);
            var relocated = changed with { Path = OnCore(testsDirectory, path) };
            Assert.Equal(
                [$"{relocated.Path}: text differs from what was compiled"],
                CompileSetViolations([relocated], CoreDirectory, AdapterFolder));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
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
    /// framework this test assembly was built for (<c>bin/&lt;Configuration&gt;/&lt;tfm&gt;</c>, plus <c>/&lt;rid&gt;</c> for App and Cli).
    /// </summary>
    private static string BuiltAssemblyPath(string assemblyName) =>
        assemblyName == TestsAssemblyName
            ? Path.Combine(TestsOutputDirectory, assemblyName + ".dll")
            : Path.Combine(BuildLayout.ProductOutputDirectory(assemblyName), assemblyName + ".dll");

    /// <summary>This test assembly's output folder, <c>bin/&lt;Configuration&gt;/&lt;tfm&gt;/&lt;rid&gt;</c>.</summary>
    private static string TestsOutputDirectory => Path.GetDirectoryName(typeof(ProjectDependencyTests).Assembly.Location)!;

    /// <summary>The configuration this test assembly was built for, from its build metadata.</summary>
    private static string BuildConfiguration => BuildLayout.Configuration;

    /// <summary>The target framework this test assembly was built for, from its build metadata.</summary>
    private static string BuildTargetFramework => BuildLayout.TargetFramework;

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

            byte[] content;
            if (embedded.TryGetValue(handle, out var source))
            {
                content = source;
            }
            else if (File.Exists(path))
            {
                content = File.ReadAllBytes(path);
            }
            else
            {
                documents.Add(new(path, null, "not on disk and not embedded"));
                continue;
            }

            var algorithm = document.HashAlgorithm.IsNil ? Guid.Empty : pdb.GetGuid(document.HashAlgorithm);
            documents.Add(VerifiedDocument(path, content, algorithm, pdb.GetBlobBytes(document.Hash)));
        }

        return documents;
    }

    /// <summary>
    /// A document whose text is <paramref name="content"/> when its SHA-256 is the checksum the
    /// compiler recorded, otherwise a document with a problem and no text. Embedded sources (which
    /// include every source generator's output) are checked the same way as files on disk.
    /// </summary>
    private static CompiledDocument VerifiedDocument(string path, byte[] content, Guid hashAlgorithm, byte[] recordedHash)
    {
        if (hashAlgorithm != Sha256DocumentHash)
        {
            return new(path, null, "no SHA-256 checksum");
        }

        return SHA256.HashData(content).AsSpan().SequenceEqual(recordedHash)
            ? new(path, Encoding.UTF8.GetString(content), null)
            : new(path, null, "text differs from what was compiled");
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

            var segments = Path.GetRelativePath(coreDirectory, document.Path).Split(Path.DirectorySeparatorChar);
            if (segments[0] == "bin"
                || (segments[0] == "obj" && !(IsGeneratedBuildFile(segments) || IsAllowedGeneratorDocument(segments))))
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

    /// <summary>
    /// Whether a document's path relative to Core is one of the build's generated files, by its
    /// name suffix, directly in <c>obj/&lt;Configuration&gt;/&lt;tfm&gt;/</c>, where the build writes
    /// them. At any other depth (a generator's output folder included) the suffix proves nothing.
    /// </summary>
    private static bool IsGeneratedBuildFile(string[] segments) =>
        segments.Length == 4
        && IsThisBuildsIntermediateFolder(segments)
        && GeneratedBuildFileSuffixes.Any(suffix => segments[3].EndsWith(suffix, StringComparison.Ordinal));

    /// <summary>
    /// Whether a path relative to Core starts <c>obj/&lt;Configuration&gt;/&lt;tfm&gt;</c> with the
    /// configuration and target framework of this build, which the tests read.
    /// </summary>
    private static bool IsThisBuildsIntermediateFolder(string[] segments) =>
        segments.Length > 3
        && segments[0] == "obj"
        && string.Equals(segments[1], BuildConfiguration, StringComparison.Ordinal)
        && string.Equals(segments[2], BuildTargetFramework, StringComparison.Ordinal);

    /// <summary>
    /// Whether a document's path relative to Core is exactly
    /// <c>obj/&lt;Configuration&gt;/&lt;tfm&gt;/&lt;generator assembly&gt;/&lt;generator type&gt;/&lt;hint&gt;.cs</c>
    /// for one of <see cref="AllowedSourceGenerators"/>. Whole segments are compared ordinally, so a
    /// file name that only imitates a generator path, another type in an allowed assembly, or an
    /// allowed generator path at any other depth does not match.
    /// </summary>
    private static bool IsAllowedGeneratorDocument(string[] segments) =>
        segments.Length == 6
        && IsThisBuildsIntermediateFolder(segments)
        && segments[5].EndsWith(".cs", StringComparison.Ordinal)
        && AllowedSourceGenerators.Any(generator =>
            string.Equals(segments[3], generator.Assembly, StringComparison.Ordinal)
            && string.Equals(segments[4], generator.Type, StringComparison.Ordinal));
}
