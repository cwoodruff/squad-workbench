using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Workbench.Core.Runtime;

namespace Workbench.Tests.Architecture;

/// <summary>
/// WB-012c, Bishop on PR #145: the compile-set guard admits generator output by the generator's
/// assembly and type names in the document path, and whoever writes a generator picks both. So
/// each generator is also bound to where it really comes from. The analyzers Core's compiler is
/// given are read from MSBuild (the <c>/analyzer:</c> arguments of Core's compile in this
/// configuration, asked for as a design-time build asks; see <see cref="QueryCoreAnalyzers"/>), and
/// every analyzer assembly that contains a source generator, or that carries the name of one, must
/// be in <see cref="KnownGeneratorAnalyzers"/>, sit in the targeting pack or in its pinned package,
/// and have the bytes of one of the reviewed builds pinned for that source and version in
/// <see cref="PinnedGeneratorAnalyzers"/> (SHA-256). The strong-name public key token is checked
/// too, but only as an extra: a public-signed copy carries the genuine token without the private
/// key, and .NET does not validate strong-name signatures, so the token proves nothing alone. A
/// generator document in Core's PDB must name a generator one of those verified analyzers contains.
/// <para>
/// Out of scope (Product Owner, 2026-12-13, "runtime integrity enforced at launch time" item 3, and
/// "PO on spec PR #143" R4: anyone who can run commands during the build is out of scope for the
/// build-time checks): MSBuild logic (<c>build/</c> and <c>buildTransitive/</c> .props and
/// .targets) shipped by the packages pinned in Core's lock file runs during the build, so it is
/// trusted and this guard does not defend against it. Such a target can tell the design-time query
/// apart from the real compile (by <c>SkipCompilerExecution</c>, <c>ProvideCommandLineArgs</c> or
/// <c>NonExistentFile</c>) and give the real compile analyzers the query never sees. The threat
/// model's section 8 row "a compromised build of a pinned dependency" covers that case.
/// </para>
/// </summary>
public sealed partial class ProjectDependencyTests
{
    private const string TargetingPackName = "Microsoft.NETCore.App";

    /// <summary>The custom attribute that makes a type a source generator for the compiler.</summary>
    private const string GeneratorAttributeNamespace = "Microsoft.CodeAnalysis";

    private const string GeneratorAttributeName = "GeneratorAttribute";

    /// <summary>
    /// Every analyzer assembly Core's compiler may be given that contains a source generator, with
    /// its source: the targeting pack (<c>Microsoft.NETCore.App.Ref/&lt;version&gt;/analyzers/dotnet/cs</c>,
    /// <see cref="GeneratorAnalyzer.Package"/> null) or the named package at the version Core's lock
    /// file pins, and its public key token. The first three are the analyzers of
    /// <see cref="AllowedSourceGenerators"/>. The others come with the targeting pack or with a
    /// package Core already references; their output is not allowed, so their documents fail the
    /// compile-set check. Any other analyzer that contains a generator is a violation.
    /// </summary>
    private static readonly GeneratorAnalyzer[] KnownGeneratorAnalyzers =
    [
        new("System.Text.RegularExpressions.Generator", null, "b03f5f7f11d50a3a"),
        new("System.Text.Json.SourceGeneration", null, "cc7b13ffcd2ddd51"),
        new("Microsoft.Extensions.Logging.Generators", "Microsoft.Extensions.Logging.Abstractions", "adb9793829ddae60"),

        // Given to every net10.0 compilation with the targeting pack. No output allowed.
        new("Microsoft.Interop.ComInterfaceGenerator", null, "b03f5f7f11d50a3a"),
        new("Microsoft.Interop.JavaScript.JSImportGenerator", null, "b03f5f7f11d50a3a"),
        new("Microsoft.Interop.LibraryImportGenerator", null, "b03f5f7f11d50a3a"),

        // Ships in Microsoft.Extensions.Options (2.17 Hosting row). No output allowed.
        new("Microsoft.Extensions.Options.SourceGeneration", "Microsoft.Extensions.Options", "adb9793829ddae60"),
    ];

    /// <summary>The package that carries the targeting pack's analyzers on nuget.org.</summary>
    private const string TargetingPackPackageId = "microsoft.netcore.app.ref";

    /// <summary>The distribution of the pins taken from a package on nuget.org; see <see cref="NuGetOrg"/>.</summary>
    private const string NuGetOrgDistribution = "nuget.org";

    /// <summary>Microsoft's macOS installer for SDK 10.0.405 (targeting pack 10.0.16), Apple silicon.</summary>
    private const string MacOsPkgSdk10_0_405Arm64 = "Microsoft macOS .pkg dotnet-sdk-10.0.405-osx-arm64";

    /// <summary>The dotnet/dotnet commit the 10.0.13 targeting pack was built from.</summary>
    private const string Commit10_0_13 = "4099f83977f4d29604a9aeb971fb0a7bc1d5f699";

    /// <summary>The dotnet/dotnet commit the 10.0.14 packages were built from.</summary>
    private const string Commit10_0_14 = "0427b9abbead3fa64c6655eb4290c537397131fa";

    /// <summary>The dotnet/dotnet commit the 10.0.16 targeting pack was built from, in every distribution pinned here.</summary>
    private const string Commit10_0_16 = "70751fcf866e05a69b085a8d9e233b5da81aef80";

    /// <summary>
    /// How a reviewer verifies a hash before pinning it. Every hash failure prints it, so a new hash
    /// is never pinned only because a build printed it.
    /// </summary>
    private const string PinReviewHint =
        "do not pin a hash only because a build printed it. Verify the file first: its Authenticode signature is valid, "
        + "covers the file's digest and chains to Microsoft Root Certificate Authority 2011; its strong-name signature "
        + "verifies against the public key in its metadata; and it is the analyzers file of the package on nuget.org at "
        + "this version, or, for an installer or distribution build, its AssemblyInformationalVersion names the same "
        + "commit as that package's file. Then add a pin to PinnedGeneratorAnalyzers with the distribution, the commit "
        + "and the size";

    /// <summary>
    /// The reviewed bytes (SHA-256) of each known generator analyzer, per source version: the
    /// <c>Microsoft.NETCore.App.Ref</c> targeting pack version, or the package version Core's lock
    /// file pins. A source version may have several pins, one per distribution whose build of the
    /// file has been reviewed, because Microsoft's distributions do not all ship the same bytes.
    /// An analyzer with a known name whose source version has no pin here, or whose bytes match none
    /// of that version's pins, is a violation, so a new SDK patch, package version or distribution
    /// fails closed until its analyzers are reviewed and pinned (the failure prints the hash and
    /// <see cref="PinReviewHint"/>, how to verify it).
    /// <para>
    /// Each pin records its provenance: the distribution, the commit in the file's
    /// <c>AssemblyInformationalVersion</c> and the file size.
    /// <see cref="EveryPinnedAnalyzerHashIsForAKnownAnalyzer"/> requires, for every source version,
    /// exactly one pin from the package on nuget.org (the <c>analyzers/dotnet/cs</c> file of
    /// <c>microsoft.netcore.app.ref</c> for the targeting pack, or the
    /// <c>analyzers/dotnet/roslyn4.4/cs</c> file the SDK gives the compiler for a package), and
    /// every other pin of that version to name the same commit. global.json pins SDK 10.0.405 exactly
    /// (<c>rollForward: disable</c>, Product Owner 2026-12-13), which ships targeting pack 10.0.16; CI's
    /// setup-dotnet installs exactly that SDK, whose pack matches the nupkg. Adopting a new SDK patch
    /// is a deliberate PR that moves global.json and adds the new pack's reviewed pins together.
    /// Targeting pack 10.0.13 (SDK 10.0.402, the earlier pin) keeps its reviewed nuget.org pins: no
    /// build with the exact pin selects it, and
    /// <see cref="AnalyzerCheckAcceptsEachReviewedBuildOfAVersionAndNoOther"/> uses one of them as
    /// the hash pinned only for another version.
    /// </para>
    /// <para>
    /// Not every pack hash matches nuget.org. Microsoft's macOS .pkg installer for SDK 10.0.405
    /// (<c>/usr/local/share/dotnet</c>, the install docs/dev/setup.md describes) ships the same
    /// commit's targeting pack 10.0.16 as a different binary, for example
    /// System.Text.Json.SourceGeneration at 202576 bytes against the nupkg's 203048. Its five
    /// generators are pinned from an arm64 install after this review (WB-012c, PR #145): the
    /// installer receipt (<c>com.microsoft.dotnet.pack.targeting.10.0.16.component.osx.arm64</c>)
    /// lists each file with the same size and CRC; each file's Authenticode signature is valid,
    /// covers its digest and chains from <c>CN=.NET</c> through Microsoft Code Signing PCA 2024 to
    /// Microsoft Root Certificate Authority 2011 (SHA-1 8f43288ad272f3103b6fb1428485ea3014c0bcfe),
    /// with a timestamp; its RSA strong-name signature verifies against the public key in its
    /// metadata (a one-byte change fails both checks); and its <c>AssemblyInformationalVersion</c>
    /// names commit 70751fcf, as the nupkg's file does. <c>codesign</c> does not apply: it reads
    /// Mach-O signatures and reports these PE files as not signed.
    /// </para>
    /// <para>
    /// Not reviewed, so not pinned, and no hash is guessed: the macOS .pkg for x64, the Windows
    /// installer and winget, Linux distribution packages and source-built SDKs. Their builds of the
    /// pack may differ from the nupkg too. On such a machine this guard fails closed with the
    /// analyzer's hash and <see cref="PinReviewHint"/>; add a pin only after that review.
    /// </para>
    /// </summary>
    private static readonly PinnedAnalyzer[] PinnedGeneratorAnalyzers =
    [
        new("System.Text.RegularExpressions.Generator", "10.0.13", "a65fc1b5eff815d2ba7e5541bcf64b15dd2199767335338523f17f9f8115087a", 371496, NuGetOrg(TargetingPackPackageId, "10.0.13"), Commit10_0_13),
        new("System.Text.Json.SourceGeneration", "10.0.13", "ff23bc71c4143eddc782400a68789885a424ffb0bdcbcd7ccd8264cee730d3d1", 203048, NuGetOrg(TargetingPackPackageId, "10.0.13"), Commit10_0_13),
        new("Microsoft.Interop.ComInterfaceGenerator", "10.0.13", "5faa5fddcb1287bddac5271e4ceaf3545063956893c01f7a51d7fe831c0d1e25", 328528, NuGetOrg(TargetingPackPackageId, "10.0.13"), Commit10_0_13),
        new("Microsoft.Interop.JavaScript.JSImportGenerator", "10.0.13", "503ba2e22f97c77be9b0091cbbf7e068dcaff68e4916146d81adc398712fdd90", 136488, NuGetOrg(TargetingPackPackageId, "10.0.13"), Commit10_0_13),
        new("Microsoft.Interop.LibraryImportGenerator", "10.0.13", "b02424a730eaea2e1fd7556d193749e07d0085f25ded0e25bf10d27cfb354393", 261928, NuGetOrg(TargetingPackPackageId, "10.0.13"), Commit10_0_13),

        new("System.Text.RegularExpressions.Generator", "10.0.16", "d3f36f2ca63a5d88c49a684ccf310efc69de8ccf0f4bc7dbaac732f4f343d951", 371496, NuGetOrg(TargetingPackPackageId, "10.0.16"), Commit10_0_16),
        new("System.Text.Json.SourceGeneration", "10.0.16", "b9d8062a5e420ab33fd944d7eb6a00596e158cd04f60b7aa7e493938bbb36f33", 203048, NuGetOrg(TargetingPackPackageId, "10.0.16"), Commit10_0_16),
        new("Microsoft.Interop.ComInterfaceGenerator", "10.0.16", "f78fa5af9f91dbdd0f68de82e6ee59bc7363b7fbc6f2ac4d253b4623852f5cb8", 328488, NuGetOrg(TargetingPackPackageId, "10.0.16"), Commit10_0_16),
        new("Microsoft.Interop.JavaScript.JSImportGenerator", "10.0.16", "ae35807b9fa1b38fd9d556b327a63000c458d7360343894510592aeb01d6ed34", 136488, NuGetOrg(TargetingPackPackageId, "10.0.16"), Commit10_0_16),
        new("Microsoft.Interop.LibraryImportGenerator", "10.0.16", "95b1600b0fed4e8a592d02fa77d8c83a954bbf8f47b60a34ff928c6896153556", 261928, NuGetOrg(TargetingPackPackageId, "10.0.16"), Commit10_0_16),

        // The same version from Microsoft's macOS .pkg installer (see the remarks above for the review).
        new("System.Text.RegularExpressions.Generator", "10.0.16", "f99b5c315c485b06def95190caa03f2892f2d162c84f656e09e55005eceda628", 371536, MacOsPkgSdk10_0_405Arm64, Commit10_0_16),
        new("System.Text.Json.SourceGeneration", "10.0.16", "341763e2810cd52db07673366be6a1f90ec81c7e3863b84951e6a65e82e6efd3", 202576, MacOsPkgSdk10_0_405Arm64, Commit10_0_16),
        new("Microsoft.Interop.ComInterfaceGenerator", "10.0.16", "6a9e3fa5420ff70c2d301667a6a85a4f5f4a761f728a6f9e4cb010b97ec3ea9b", 328488, MacOsPkgSdk10_0_405Arm64, Commit10_0_16),
        new("Microsoft.Interop.JavaScript.JSImportGenerator", "10.0.16", "cdb22116ea880ed3ceea9c447771a9170f6f9100efe2b9190b4d13ac9ad496f7", 136528, MacOsPkgSdk10_0_405Arm64, Commit10_0_16),
        new("Microsoft.Interop.LibraryImportGenerator", "10.0.16", "66086d3bf035b57085bc57c0f53361eee69904470d3d78317d931fba8982c85e", 261928, MacOsPkgSdk10_0_405Arm64, Commit10_0_16),

        new("Microsoft.Extensions.Logging.Generators", "10.0.14", "3ba99d8b7990134d864380b25e34da338959d825880a2144748cfb94d71fb3fe", 80168, NuGetOrg("microsoft.extensions.logging.abstractions", "10.0.14"), Commit10_0_14),
        new("Microsoft.Extensions.Options.SourceGeneration", "10.0.14", "40089537a63c8ae1aee1623668ddf738bc68615f0239c8951560b94d64eafa92", 134440, NuGetOrg("microsoft.extensions.options", "10.0.14"), Commit10_0_14),
    ];

    private static readonly Lazy<CoreAnalyzerQuery> CoreBuildAnalyzers = new(QueryCoreAnalyzers);

    [Fact]
    public void EveryAllowedSourceGeneratorHasAKnownSource()
    {
        foreach (var (assembly, _) in AllowedSourceGenerators)
        {
            Assert.Contains(KnownGeneratorAnalyzers, known => known.Assembly == assembly);
        }
    }

    /// <summary>
    /// Every pin names a known generator analyzer and a known source version, with its provenance;
    /// see <see cref="PinViolations"/>.
    /// </summary>
    [Fact]
    public void EveryPinnedAnalyzerHashIsForAKnownAnalyzer()
    {
        Assert.Empty(PinViolations(PinnedGeneratorAnalyzers));

        // Several reviewed builds of one version are allowed: 10.0.16 has the nupkg's and the macOS .pkg's.
        Assert.Equal(
            [NuGetOrg(TargetingPackPackageId, "10.0.16"), MacOsPkgSdk10_0_405Arm64],
            PinnedGeneratorAnalyzers
                .Where(pin => pin is { Assembly: "System.Text.Json.SourceGeneration", SourceVersion: "10.0.16" })
                .Select(pin => pin.Distribution));
    }

    /// <summary>
    /// Negative controls for <see cref="PinViolations"/>: a pin for an unknown analyzer, a pin for a
    /// version with no nuget.org pin (an unknown version), a second nuget.org pin for one version, a
    /// repeated hash, an installer pin of another commit, and malformed fields are each rejected.
    /// </summary>
    [Fact]
    public void PinCheckRejectsUnknownAnalyzersVersionsAndUnprovenPins()
    {
        const string Json = "System.Text.Json.SourceGeneration";
        var hash = new string('a', 64);
        var other = new string('b', 64);
        var reference = new PinnedAnalyzer(Json, "10.0.16", hash, 1, NuGetOrg(TargetingPackPackageId, "10.0.16"), Commit10_0_16);
        var installer = reference with { Sha256 = other, Distribution = "Some installer" };

        Assert.Empty(PinViolations([reference, installer]));

        foreach (var (pins, expected) in new (PinnedAnalyzer[], string)[]
        {
            ([reference with { Assembly = "Some.Generator" }], "Some.Generator 10.0.16: not a known generator analyzer"),
            ([installer with { SourceVersion = "10.0.99" }], $"{Json} 10.0.99: needs exactly one pin from {NuGetOrg(TargetingPackPackageId, "10.0.99")}, has 0"),
            ([reference, installer with { Distribution = reference.Distribution }], $"{Json} 10.0.16: needs exactly one pin from {reference.Distribution}, has 2"),
            ([reference, installer with { Sha256 = hash }], $"{Json} 10.0.16: SHA-256 {hash} is pinned more than once"),
            ([reference, installer with { BuildCommit = Commit10_0_13 }], $"{Json} 10.0.16: {installer.Distribution} names commit {Commit10_0_13}, not the nuget.org file's {Commit10_0_16}"),
            ([reference with { Sha256 = "A" + hash[1..] }], $"{Json} 10.0.16: SHA-256 'A{hash[1..]}' is not lower-case hex"),
            ([reference with { BuildCommit = "70751fcf" }], $"{Json} 10.0.16: commit '70751fcf' is not a full commit"),
            ([reference with { Size = 0 }], $"{Json} 10.0.16: size 0 is not a file size"),
            ([reference with { SourceVersion = "10.0" }], $"{Json} 10.0: source version '10.0' is not major.minor.patch"),
            ([installer with { Distribution = " " }, reference], $"{Json} 10.0.16: a pin has no distribution"),
        })
        {
            Assert.Contains(expected, PinViolations(pins));
        }
    }

    /// <summary>
    /// On the real build: every analyzer Core's compiler is given that contains a generator, or is
    /// named like one, comes from its known source with its pinned SHA-256; and every generator
    /// document in Core's PDB names a generator that one of those verified analyzers contains.
    /// </summary>
    [Fact]
    public void CoreGeneratorsComeFromTheTargetingPackOrTheirPinnedPackage()
    {
        var (analyzers, sources) = CoreAnalyzers();

        // The read works: the build gives Core the three allowed generators, with their types.
        foreach (var (assembly, type) in AllowedSourceGenerators)
        {
            Assert.Contains(analyzers, analyzer => analyzer.Name == assembly && analyzer.Generators.Contains(type));
        }

        var violations = AnalyzerViolations(analyzers, sources);
        Assert.True(
            violations.Count == 0,
            "Workbench.Core is given a source generator that is not from its known source: "
            + string.Join(" | ", violations)
            + " | analyzers: " + string.Join(", ", analyzers.Select(analyzer => $"{analyzer.Name} {analyzer.Version} {analyzer.PublicKeyToken} sha256:{analyzer.Sha256} {analyzer.Path}")));

        var unbound = GeneratorDocumentsWithoutAnalyzer(CompiledDocuments(typeof(ISessionRuntime).Assembly.Location), CoreDirectory, analyzers);
        Assert.True(unbound.Count == 0, "Generated documents in Workbench.Core.pdb from no verified analyzer: " + string.Join(", ", unbound));
    }

    /// <summary>
    /// Positive controls, Bishop's repro included: analyzers built here as fixtures, given to the
    /// check with Core's real ones. An analyzer named <c>Microsoft.Extensions.Logging.Generators</c>
    /// that contains <c>LoggerMessageGenerator</c> but sits outside the package fails, as do an
    /// unknown generator, a spoof of a known generator that may not emit, the genuine logging
    /// generator copied elsewhere, and a spoof placed in the trusted folder without the public key
    /// token. An analyzer without a generator, such as the SDK's code analyzers, passes. The
    /// public-signed spoofs are in <see cref="AnalyzerCheckFlagsPublicSignedSpoofsInTheTrustedFolders"/>.
    /// </summary>
    [Fact]
    public void AnalyzerCheckFlagsSpoofedGenerators()
    {
        var (analyzers, sources) = CoreAnalyzers();
        var genuineLogging = Assert.Single(analyzers, analyzer => analyzer.Name == "Microsoft.Extensions.Logging.Generators");

        var directory = Directory.CreateTempSubdirectory("wb012c-analyzers-");
        try
        {
            var trustedFolder = Directory.CreateDirectory(Path.Combine(directory.FullName, "pack", "analyzers", "dotnet", "cs")).FullName;
            var copiedLogging = Path.Combine(directory.FullName, "copy", Path.GetFileName(genuineLogging.Path));
            Directory.CreateDirectory(Path.GetDirectoryName(copiedLogging)!);
            File.Copy(genuineLogging.Path, copiedLogging);

            var spoofedLogging = EmitAnalyzerFixture(
                directory.FullName, "Microsoft.Extensions.Logging.Generators", "Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator");
            var unknown = EmitAnalyzerFixture(directory.FullName, "Some.Generator", "Some.Generator.Gen");
            var spoofedInert = EmitAnalyzerFixture(
                directory.FullName, "Microsoft.Interop.LibraryImportGenerator", "Microsoft.Interop.LibraryImportGenerator");
            var spoofedNameOnly = EmitAnalyzerFixture(directory.FullName, "System.Text.RegularExpressions.Generator", generatorType: null);
            var plainAnalyzer = EmitAnalyzerFixture(directory.FullName, "Some.Analyzer", generatorType: null);
            var spoofedInTrustedFolder = EmitAnalyzerFixture(
                trustedFolder, "System.Text.Json.SourceGeneration", "System.Text.Json.SourceGeneration.JsonSourceGenerator");

            // The fixtures read as Bishop's analyzer would: the name and the generator type are there.
            var spoof = ReadAnalyzer(spoofedLogging);
            Assert.Equal("Microsoft.Extensions.Logging.Generators", spoof.Name);
            Assert.Equal(["Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator"], spoof.Generators);
            Assert.Equal(string.Empty, spoof.PublicKeyToken);

            var genuineAndFixtures = analyzers
                .Concat(new[] { copiedLogging, spoofedLogging, unknown, spoofedInert, spoofedNameOnly, plainAnalyzer }.Select(ReadAnalyzer))
                .ToList();
            var flagged = AnalyzerViolations(genuineAndFixtures, sources)
                .Select(violation => violation.Split(": ", 2)[0])
                .ToList();

            Assert.Equal(
                new[]
                {
                    copiedLogging, // genuine bytes and token, wrong place
                    spoofedLogging, spoofedLogging, spoofedLogging, // Bishop's spoof: wrong place, no token, other bytes
                    unknown, // a generator that is not known
                    spoofedInert, spoofedInert, spoofedInert, // a spoof of a known generator that may not emit
                    spoofedNameOnly, spoofedNameOnly, spoofedNameOnly, // an allowed name, no generator type, wrong place, no token, other bytes
                }.Order(StringComparer.Ordinal),
                flagged.Order(StringComparer.Ordinal));

            // In the trusted folder, an unsigned spoof fails on its bytes (and, as an extra, its token).
            var inTrustedFolder = AnalyzerViolations(
                [ReadAnalyzer(spoofedInTrustedFolder)], sources with { TargetingPackAnalyzers = trustedFolder });
            Assert.Equal(
                [
                    $"{spoofedInTrustedFolder}: public key token '' is not cc7b13ffcd2ddd51",
                    $"{spoofedInTrustedFolder}: SHA-256 {ReadAnalyzer(spoofedInTrustedFolder).Sha256} is not one pinned for System.Text.Json.SourceGeneration from the targeting pack {sources.TargetingPackVersion}; {PinReviewHint}",
                ],
                inTrustedFolder);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Positive control, Bishop's Gap 2 on PR #145: a spoof public-signed with the genuine public
    /// key and no private key (as <c>PublicSign=true</c> builds it: the key in the metadata, the
    /// strong-name flag set, the signature left empty) carries the genuine public key token, and
    /// .NET does not check the signature. Placed exactly where the genuine analyzer sits, in the
    /// targeting pack's folder or in its pinned package's <c>roslyn4.4/cs</c> folder, it passes the
    /// location and token checks and fails only on its SHA-256.
    /// </summary>
    [Fact]
    public void AnalyzerCheckFlagsPublicSignedSpoofsInTheTrustedFolders()
    {
        var (analyzers, sources) = CoreAnalyzers();
        const string Json = "System.Text.Json.SourceGeneration";
        const string Logging = "Microsoft.Extensions.Logging.Generators";
        const string LoggingPackage = "Microsoft.Extensions.Logging.Abstractions";
        var genuineJson = Assert.Single(analyzers, analyzer => analyzer.Name == Json);
        var genuineLogging = Assert.Single(analyzers, analyzer => analyzer.Name == Logging);

        var directory = Directory.CreateTempSubdirectory("wb012c-public-signed-");
        try
        {
            var packFolder = Directory.CreateDirectory(Path.Combine(directory.FullName, "pack", "analyzers", "dotnet", "cs")).FullName;
            var packageAnalyzers = Path.Combine(directory.FullName, "package", "analyzers", "dotnet");
            var packageFolder = Directory.CreateDirectory(Path.Combine(packageAnalyzers, "roslyn4.4", "cs")).FullName;
            var trusted = sources with
            {
                TargetingPackAnalyzers = packFolder,
                PackageAnalyzers = new Dictionary<string, string>(sources.PackageAnalyzers, StringComparer.Ordinal) { [LoggingPackage] = packageAnalyzers },
            };

            var spoofedJson = EmitAnalyzerFixture(
                packFolder, Json, "System.Text.Json.SourceGeneration.JsonSourceGenerator", PublicKeyOf(genuineJson.Path));
            var spoofedLogging = EmitAnalyzerFixture(
                packageFolder, Logging, "Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator", PublicKeyOf(genuineLogging.Path));

            foreach (var (spoofPath, genuine, source) in new[]
            {
                (spoofedJson, genuineJson, $"the targeting pack {sources.TargetingPackVersion}"),
                (spoofedLogging, genuineLogging, $"{LoggingPackage} {sources.PackageVersions[LoggingPackage]}"),
            })
            {
                // The fixture is a public-signed spoof: the genuine token, a generator, other bytes.
                using (var pe = new PEReader(File.OpenRead(spoofPath)))
                {
                    Assert.True(pe.PEHeaders.CorHeader!.Flags.HasFlag(CorFlags.StrongNameSigned), $"{spoofPath} is not marked strong-name signed.");
                }

                var spoof = ReadAnalyzer(spoofPath);
                Assert.Equal(genuine.PublicKeyToken, spoof.PublicKeyToken);
                Assert.NotEmpty(spoof.Generators);
                Assert.NotEqual(genuine.Sha256, spoof.Sha256);

                Assert.Equal(
                    [$"{spoofPath}: SHA-256 {spoof.Sha256} is not one pinned for {genuine.Name} from {source}; {PinReviewHint}"],
                    AnalyzerViolations([spoof], trusted));
            }

            // The genuine analyzers, in their real folders, pass the same check.
            Assert.Empty(AnalyzerViolations([genuineJson, genuineLogging], sources));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>
    /// A known analyzer from a source version with no pin fails closed, whatever its bytes, and the
    /// failure gives the hash to review.
    /// </summary>
    [Fact]
    public void AnalyzerCheckFailsClosedOnAnUnpinnedSourceVersion()
    {
        var (analyzers, sources) = CoreAnalyzers();
        var genuineJson = Assert.Single(analyzers, analyzer => analyzer.Name == "System.Text.Json.SourceGeneration");

        Assert.Equal(
            [$"{genuineJson.Path}: no SHA-256 is pinned for System.Text.Json.SourceGeneration from the targeting pack 99.0.0, so sha256:{genuineJson.Sha256} is unreviewed; {PinReviewHint}"],
            AnalyzerViolations([genuineJson], sources with { TargetingPackVersion = "99.0.0" }));
    }

    /// <summary>
    /// Bishop on PR #145 at 45d8d29: a source version with several reviewed builds accepts the bytes
    /// of each (here targeting pack 10.0.16 from the nupkg and from the macOS .pkg, whichever this
    /// machine has), and still rejects a hash pinned only for another version or not pinned at all.
    /// </summary>
    [Fact]
    public void AnalyzerCheckAcceptsEachReviewedBuildOfAVersionAndNoOther()
    {
        var (analyzers, sources) = CoreAnalyzers();
        const string Json = "System.Text.Json.SourceGeneration";
        var genuineJson = Assert.Single(analyzers, analyzer => analyzer.Name == Json);
        var at10_0_16 = sources with { TargetingPackVersion = "10.0.16" };
        AnalyzerAssembly WithHash(string sha256) => genuineJson with { Sha256 = sha256 };

        var builds = PinnedGeneratorAnalyzers.Where(pin => pin is { Assembly: Json, SourceVersion: "10.0.16" }).ToList();
        Assert.Equal(2, builds.Count);
        foreach (var build in builds)
        {
            Assert.Empty(AnalyzerViolations([WithHash(build.Sha256)], at10_0_16));
        }

        var pinnedFor10_0_13 = Assert.Single(PinnedGeneratorAnalyzers, pin => pin is { Assembly: Json, SourceVersion: "10.0.13" }).Sha256;
        var unpinned = new string('0', 64);
        foreach (var sha256 in new[] { pinnedFor10_0_13, unpinned })
        {
            Assert.Equal(
                [$"{genuineJson.Path}: SHA-256 {sha256} is not one pinned for {Json} from the targeting pack 10.0.16; {PinReviewHint}"],
                AnalyzerViolations([WithHash(sha256)], at10_0_16));
        }
    }

    /// <summary>
    /// The PDB binding: a generator document whose assembly and type segments name an allowed
    /// generator binds only when a verified analyzer of that name contains that generator type.
    /// </summary>
    [Fact]
    public void GeneratorDocumentsBindOnlyToAnalyzersThatContainTheGenerator()
    {
        var obj = Path.Combine(CoreDirectory, "obj", BuildConfiguration, BuildTargetFramework);
        const string Logging = "Microsoft.Extensions.Logging.Generators";
        const string LoggingType = "Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator";
        var bound = Path.Combine(obj, Logging, LoggingType, "LoggerMessage.g.cs");
        var otherType = Path.Combine(obj, Logging, "Microsoft.Extensions.Logging.Generators.Other", "Leak.g.cs");
        var otherAssembly = Path.Combine(obj, "System.Text.Json.SourceGeneration", "System.Text.Json.SourceGeneration.JsonSourceGenerator", "Leak.g.cs");

        CompiledDocument[] documents =
        [
            new(bound, "namespace Workbench.Core;", null),
            new(otherType, "namespace Workbench.Core;", null),
            new(otherAssembly, "namespace Workbench.Core;", null),
            new(Path.Combine(obj, "Workbench.Core.AssemblyInfo.cs"), "namespace Workbench.Core;", null),
        ];
        AnalyzerAssembly[] analyzers = [new("/x/Logging.dll", Logging, "10.0.0.0", "adb9793829ddae60", "00", [LoggingType])];

        Assert.Equal([otherType, otherAssembly], GeneratorDocumentsWithoutAnalyzer(documents, CoreDirectory, analyzers));
    }

    // ---- Helpers --------------------------------------------------------------------------

    /// <summary>An analyzer assembly that contains a source generator, and where it must come from.</summary>
    /// <param name="Assembly">The assembly's simple name, from its metadata.</param>
    /// <param name="Package">The NuGet package that ships it, or null for the targeting pack.</param>
    /// <param name="PublicKeyToken">
    /// The strong-name public key token it must carry. An extra check only: a public-signed copy
    /// carries it too. <see cref="PinnedGeneratorAnalyzers"/> is what binds the bytes.
    /// </param>
    private sealed record GeneratorAnalyzer(string Assembly, string? Package, string PublicKeyToken);

    /// <summary>
    /// One reviewed SHA-256 a known generator analyzer may have when it comes from
    /// <paramref name="SourceVersion"/>, with the provenance of the file it was taken from.
    /// </summary>
    /// <param name="Assembly">The analyzer's simple name, as in <see cref="KnownGeneratorAnalyzers"/>.</param>
    /// <param name="SourceVersion">The targeting pack version, or the package version Core's lock file pins.</param>
    /// <param name="Sha256">The lower-case hex SHA-256 of the analyzer file.</param>
    /// <param name="Size">The file's size in bytes.</param>
    /// <param name="Distribution">
    /// Where the file was taken from: <see cref="NuGetOrg"/> for the package on nuget.org, or the
    /// named installer or distribution, such as <see cref="MacOsPkgSdk10_0_405Arm64"/>.
    /// </param>
    /// <param name="BuildCommit">The commit in the file's <c>AssemblyInformationalVersion</c> (after the '+').</param>
    private sealed record PinnedAnalyzer(string Assembly, string SourceVersion, string Sha256, long Size, string Distribution, string BuildCommit);

    /// <summary>The distribution name of a package on nuget.org, as <see cref="PinnedAnalyzer.Distribution"/> records it.</summary>
    private static string NuGetOrg(string packageId, string version) => $"{NuGetOrgDistribution} {packageId} {version}";

    /// <summary>
    /// What is wrong with a set of pins, each starting with the analyzer and source version. Every
    /// pin must name a known generator analyzer, a major.minor.patch source version, a lower-case
    /// SHA-256, a size, a distribution and a full commit, and no hash may be pinned twice. A source
    /// version is known only when exactly one of its pins is the file of the package on nuget.org
    /// (<c>microsoft.netcore.app.ref</c> for the targeting pack, else the known package), and every
    /// other pin of that version, from an installer or another distribution, names that file's
    /// commit: a second build of the same source, never a build of other code.
    /// </summary>
    private static List<string> PinViolations(IReadOnlyCollection<PinnedAnalyzer> pins)
    {
        var violations = new List<string>();
        foreach (var pin in pins)
        {
            var where = $"{pin.Assembly} {pin.SourceVersion}";
            if (!KnownGeneratorAnalyzers.Any(known => string.Equals(known.Assembly, pin.Assembly, StringComparison.Ordinal)))
            {
                violations.Add($"{where}: not a known generator analyzer");
            }

            if (!Regex.IsMatch(pin.SourceVersion, "^[0-9]+\\.[0-9]+\\.[0-9]+$"))
            {
                violations.Add($"{where}: source version '{pin.SourceVersion}' is not major.minor.patch");
            }

            if (!Regex.IsMatch(pin.Sha256, "^[0-9a-f]{64}$"))
            {
                violations.Add($"{where}: SHA-256 '{pin.Sha256}' is not lower-case hex");
            }

            if (!Regex.IsMatch(pin.BuildCommit, "^[0-9a-f]{40}$"))
            {
                violations.Add($"{where}: commit '{pin.BuildCommit}' is not a full commit");
            }

            if (pin.Size <= 0)
            {
                violations.Add($"{where}: size {pin.Size} is not a file size");
            }

            if (string.IsNullOrWhiteSpace(pin.Distribution))
            {
                violations.Add($"{where}: a pin has no distribution");
            }
        }

        foreach (var repeated in pins.GroupBy(pin => pin.Sha256, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            var first = repeated.First();
            violations.Add($"{first.Assembly} {first.SourceVersion}: SHA-256 {repeated.Key} is pinned more than once");
        }

        foreach (var version in pins.GroupBy(pin => (pin.Assembly, pin.SourceVersion)))
        {
            var known = KnownGeneratorAnalyzers.SingleOrDefault(entry => string.Equals(entry.Assembly, version.Key.Assembly, StringComparison.Ordinal));
            if (known is null)
            {
                continue;
            }

            // The reference build: the analyzers file of the package on nuget.org at this version.
            var where = $"{version.Key.Assembly} {version.Key.SourceVersion}";
            var reference = NuGetOrg(known.Package?.ToLowerInvariant() ?? TargetingPackPackageId, version.Key.SourceVersion);
            var fromNuGet = version.Where(pin => string.Equals(pin.Distribution, reference, StringComparison.Ordinal)).ToList();
            if (fromNuGet.Count != 1)
            {
                violations.Add($"{where}: needs exactly one pin from {reference}, has {fromNuGet.Count}");
                continue;
            }

            foreach (var pin in version.Where(pin => !ReferenceEquals(pin, fromNuGet[0])))
            {
                if (!string.Equals(pin.BuildCommit, fromNuGet[0].BuildCommit, StringComparison.Ordinal))
                {
                    violations.Add($"{where}: {pin.Distribution} names commit {pin.BuildCommit}, not the nuget.org file's {fromNuGet[0].BuildCommit}");
                }
            }
        }

        return violations;
    }

    /// <summary>One analyzer assembly as the compiler is given it, read from its metadata.</summary>
    private sealed record AnalyzerAssembly(string Path, string Name, string Version, string PublicKeyToken, string Sha256, string[] Generators);

    /// <summary>
    /// The trusted analyzer folders of this build, the targeting pack's and each known package's,
    /// with the versions those pins are looked up by.
    /// </summary>
    private sealed record AnalyzerSources(
        string TargetingPackAnalyzers,
        string TargetingPackVersion,
        Dictionary<string, string> PackageAnalyzers,
        Dictionary<string, string> PackageVersions);

    /// <summary>What MSBuild resolved for Core's compile in this configuration.</summary>
    private sealed record CoreAnalyzerQuery(
        IReadOnlyList<string> AnalyzerPaths, string TargetingPackDirectory, string TargetingPackRoot, string NuGetPackageRoot, string TargetFramework);

    private static (List<AnalyzerAssembly> Analyzers, AnalyzerSources Sources) CoreAnalyzers()
    {
        var query = CoreBuildAnalyzers.Value;
        Assert.Equal(BuildTargetFramework, query.TargetFramework);

        // The targeting pack is the SDK's own Microsoft.NETCore.App.Ref/<version>.
        var packParent = Path.Combine(query.TargetingPackRoot, TargetingPackName + ".Ref");
        Assert.True(
            string.Equals(Path.GetDirectoryName(query.TargetingPackDirectory), packParent, StringComparison.Ordinal),
            $"The {TargetingPackName} targeting pack is at {query.TargetingPackDirectory}, not in {packParent}.");

        using var lockFile = LoadLockFile("src", CoreProjectName);
        var entries = LockFileEntries(lockFile).ToDictionary(entry => entry.Name, entry => entry.Value, StringComparer.Ordinal);
        var packages = new Dictionary<string, string>(StringComparer.Ordinal);
        var versions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var package in KnownGeneratorAnalyzers.Select(known => known.Package).OfType<string>().Distinct())
        {
            // Pinned: a direct reference to exactly one version, which the lock file resolved.
            Assert.True(entries.TryGetValue(package, out var entry), $"{package} is not in Workbench.Core's lock file.");
            var version = entry.GetProperty("resolved").GetString()!;
            Assert.Equal("Direct", entry.GetProperty("type").GetString());
            Assert.Equal($"[{version}, {version}]", entry.GetProperty("requested").GetString());

            packages[package] = Path.Combine(query.NuGetPackageRoot, package.ToLowerInvariant(), version, "analyzers", "dotnet");
            versions[package] = version;
        }

        var sources = new AnalyzerSources(
            Path.Combine(query.TargetingPackDirectory, "analyzers", "dotnet", "cs"),
            Path.GetFileName(query.TargetingPackDirectory),
            packages,
            versions);
        return (query.AnalyzerPaths.Select(ReadAnalyzer).ToList(), sources);
    }

    /// <summary>
    /// Violations of the analyzer rules, each starting with the analyzer path and ": ". An analyzer
    /// that contains a generator, or has the name of a known generator analyzer, must be known,
    /// must sit directly in the targeting pack's analyzer folder or in its package's
    /// <c>analyzers/dotnet/[roslyn*/]cs</c> folder, must have the SHA-256 pinned for that source's
    /// version, and must carry the known public key token (an extra; the hash is the binding).
    /// </summary>
    private static List<string> AnalyzerViolations(IEnumerable<AnalyzerAssembly> analyzers, AnalyzerSources sources)
    {
        var violations = new List<string>();
        foreach (var analyzer in analyzers)
        {
            var known = KnownGeneratorAnalyzers.SingleOrDefault(entry => string.Equals(entry.Assembly, analyzer.Name, StringComparison.Ordinal));
            if (known is null)
            {
                if (analyzer.Generators.Length > 0)
                {
                    violations.Add($"{analyzer.Path}: {analyzer.Name} contains source generators ({string.Join(", ", analyzer.Generators)}) and is not a known generator analyzer");
                }

                continue;
            }

            var folder = Path.GetDirectoryName(analyzer.Path)!;
            var inSource = known.Package is null
                ? string.Equals(folder, sources.TargetingPackAnalyzers, StringComparison.Ordinal)
                : sources.PackageAnalyzers.TryGetValue(known.Package, out var packageAnalyzers) && IsPackageAnalyzerFolder(folder, packageAnalyzers);
            if (!inSource)
            {
                violations.Add($"{analyzer.Path}: {analyzer.Name} is not from {known.Package ?? "the targeting pack"}");
            }

            if (!string.Equals(analyzer.PublicKeyToken, known.PublicKeyToken, StringComparison.Ordinal))
            {
                violations.Add($"{analyzer.Path}: public key token '{analyzer.PublicKeyToken}' is not {known.PublicKeyToken}");
            }

            var (sourceName, sourceVersion) = known.Package is null
                ? ("the targeting pack", sources.TargetingPackVersion)
                : (known.Package, sources.PackageVersions.GetValueOrDefault(known.Package, string.Empty));
            // Any reviewed build of this source version matches; see PinnedGeneratorAnalyzers.
            var pins = PinnedGeneratorAnalyzers
                .Where(pin => string.Equals(pin.Assembly, known.Assembly, StringComparison.Ordinal)
                    && string.Equals(pin.SourceVersion, sourceVersion, StringComparison.Ordinal))
                .ToList();
            if (pins.Count == 0)
            {
                violations.Add($"{analyzer.Path}: no SHA-256 is pinned for {known.Assembly} from {sourceName} {sourceVersion}, so sha256:{analyzer.Sha256} is unreviewed; {PinReviewHint}");
            }
            else if (!pins.Any(pin => string.Equals(analyzer.Sha256, pin.Sha256, StringComparison.Ordinal)))
            {
                violations.Add($"{analyzer.Path}: SHA-256 {analyzer.Sha256} is not one pinned for {known.Assembly} from {sourceName} {sourceVersion}; {PinReviewHint}");
            }
        }

        return violations;
    }

    /// <summary>Whether <paramref name="folder"/> is <c>&lt;package analyzers&gt;/cs</c> or <c>&lt;package analyzers&gt;/roslyn*/cs</c>.</summary>
    private static bool IsPackageAnalyzerFolder(string folder, string packageAnalyzers) =>
        IsUnder(folder, packageAnalyzers)
        && Path.GetRelativePath(packageAnalyzers, folder).Split(Path.DirectorySeparatorChar) switch
        {
            ["cs"] => true,
            [var roslyn, "cs"] => roslyn.StartsWith("roslyn", StringComparison.Ordinal),
            _ => false,
        };

    /// <summary>
    /// Generated documents (<c>obj/&lt;Configuration&gt;/&lt;tfm&gt;/&lt;assembly&gt;/&lt;type&gt;/&lt;hint&gt;</c>)
    /// whose assembly and type no analyzer in <paramref name="analyzers"/> contains.
    /// </summary>
    private static List<string> GeneratorDocumentsWithoutAnalyzer(
        IEnumerable<CompiledDocument> documents, string coreDirectory, IReadOnlyCollection<AnalyzerAssembly> analyzers) =>
        documents
            .Where(document => IsUnder(document.Path, coreDirectory))
            .Select(document => (document.Path, Segments: Path.GetRelativePath(coreDirectory, document.Path).Split(Path.DirectorySeparatorChar)))
            .Where(item => item.Segments.Length == 6 && item.Segments[0] == "obj")
            .Where(item => !analyzers.Any(analyzer =>
                string.Equals(analyzer.Name, item.Segments[3], StringComparison.Ordinal) && analyzer.Generators.Contains(item.Segments[4], StringComparer.Ordinal)))
            .Select(item => item.Path)
            .ToList();

    /// <summary>
    /// Reads an analyzer assembly's identity from its metadata (not its file name), its SHA-256,
    /// and the full names of its types that carry <c>Microsoft.CodeAnalysis.GeneratorAttribute</c>,
    /// which is how the compiler finds generators.
    /// </summary>
    private static AnalyzerAssembly ReadAnalyzer(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var pe = new PEReader(new MemoryStream(bytes));
        Assert.True(pe.HasMetadata, $"{path} is not a .NET assembly.");
        var metadata = pe.GetMetadataReader();
        var definition = metadata.GetAssemblyDefinition();

        // The token the runtime computes from the public key in the metadata (empty when unsigned).
        var token = Convert.ToHexStringLower(definition.GetAssemblyName().GetPublicKeyToken() ?? []);

        var generators = metadata.TypeDefinitions
            .Select(metadata.GetTypeDefinition)
            .Where(type => type.GetCustomAttributes().Any(handle => IsGeneratorAttribute(metadata, metadata.GetCustomAttribute(handle))))
            .Select(type => FullTypeName(metadata, type))
            .ToArray();

        return new(
            Path.GetFullPath(path),
            metadata.GetString(definition.Name),
            definition.Version.ToString(),
            token,
            Convert.ToHexStringLower(SHA256.HashData(bytes)),
            generators);
    }

    private static bool IsGeneratorAttribute(MetadataReader metadata, CustomAttribute attribute)
    {
        EntityHandle attributeType = attribute.Constructor.Kind switch
        {
            HandleKind.MemberReference => metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent,
            HandleKind.MethodDefinition => metadata.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType(),
            _ => default,
        };

        return attributeType.Kind switch
        {
            HandleKind.TypeReference => metadata.GetTypeReference((TypeReferenceHandle)attributeType) is var reference
                && metadata.StringComparer.Equals(reference.Namespace, GeneratorAttributeNamespace)
                && metadata.StringComparer.Equals(reference.Name, GeneratorAttributeName),
            HandleKind.TypeDefinition => metadata.GetTypeDefinition((TypeDefinitionHandle)attributeType) is var definition
                && metadata.StringComparer.Equals(definition.Namespace, GeneratorAttributeNamespace)
                && metadata.StringComparer.Equals(definition.Name, GeneratorAttributeName),
            _ => false,
        };
    }

    private static string FullTypeName(MetadataReader metadata, TypeDefinition type)
    {
        var name = metadata.GetString(type.Name);
        if (type.GetDeclaringType() is { IsNil: false } declaring)
        {
            return FullTypeName(metadata, metadata.GetTypeDefinition(declaring)) + "+" + name;
        }

        var ns = metadata.GetString(type.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    /// <summary>
    /// Asks MSBuild what Core's compiler is given, as a design-time build does: the <c>Compile</c>
    /// target runs with the compiler call skipped, and the <c>/analyzer:</c> arguments of the
    /// compiler command line it would have run are read back. Analyzer items that targets add
    /// before the compile are included when those targets run the same way in this query as in a
    /// real build. A target that tests <c>SkipCompilerExecution</c>, <c>ProvideCommandLineArgs</c>
    /// or <c>NonExistentFile</c> can behave differently here, so the real compile may be given
    /// analyzers this query does not see. That needs MSBuild logic in Core or in a package pinned in
    /// Core's lock file, which runs during the build and is trusted and out of scope for this guard
    /// (Product Owner, 2026-12-13; see the class summary). Nothing is compiled; Core's assembly is
    /// untouched.
    /// </summary>
    private static CoreAnalyzerQuery QueryCoreAnalyzers()
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet")
        {
            WorkingDirectory = RepositoryLayout.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[]
        {
            "msbuild", CoreProjectFile, "-nologo", "-nodeReuse:false",
            $"-p:Configuration={BuildConfiguration}", "-t:Compile",
            "-p:SkipCompilerExecution=true", "-p:ProvideCommandLineArgs=true", "-p:NonExistentFile=__NonExistentFile__",
            "-getItem:CscCommandLineArgs", "-getItem:ResolvedTargetingPack",
            "-getProperty:NuGetPackageRoot", "-getProperty:NetCoreTargetingPackRoot", "-getProperty:TargetFramework",
        })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(TimeSpan.FromMinutes(3)), "dotnet msbuild did not finish in 3 minutes.");
        Assert.True(process.ExitCode == 0, $"dotnet msbuild failed ({process.ExitCode}): {output} {error.Result}");

        using var json = JsonDocument.Parse(output[output.IndexOf('{', StringComparison.Ordinal)..]);
        var properties = json.RootElement.GetProperty("Properties");
        var items = json.RootElement.GetProperty("Items");

        var analyzers = items.GetProperty("CscCommandLineArgs").EnumerateArray()
            .Select(item => item.GetProperty("Identity").GetString()!)
            .Where(argument => argument.StartsWith("/analyzer:", StringComparison.Ordinal))
            .Select(argument => Path.GetFullPath(argument["/analyzer:".Length..].Trim('"')))
            .ToList();

        var pack = Assert.Single(
            items.GetProperty("ResolvedTargetingPack").EnumerateArray(),
            item => item.GetProperty("Identity").GetString() == TargetingPackName);

        return new(
            analyzers,
            Path.GetFullPath(pack.GetProperty("Path").GetString()!),
            Path.GetFullPath(properties.GetProperty("NetCoreTargetingPackRoot").GetString()!),
            Path.GetFullPath(properties.GetProperty("NuGetPackageRoot").GetString()!),
            properties.GetProperty("TargetFramework").GetString()!);
    }

    /// <summary>
    /// A test fixture analyzer: an assembly named <paramref name="assemblyName"/>, written to
    /// <paramref name="directory"/>, with a type <paramref name="generatorType"/> that carries its
    /// own <c>Microsoft.CodeAnalysis.GeneratorAttribute</c>, as a spoofed generator would. Without
    /// <paramref name="publicKey"/> it has no strong name. With it, it is public-signed as
    /// <c>PublicSign=true</c> builds it: the public key in the metadata, the strong-name flag set
    /// in the CLI header and the signature space left as zeros, since there is no private key.
    /// Returns the file path.
    /// </summary>
    private static string EmitAnalyzerFixture(string directory, string assemblyName, string? generatorType, byte[]? publicKey = null)
    {
        var name = new AssemblyName(assemblyName);
        if (publicKey is not null)
        {
            name.SetPublicKey(publicKey);
            name.Flags |= AssemblyNameFlags.PublicKey;
        }

        var builder = new PersistedAssemblyBuilder(name, typeof(object).Assembly);
        var module = builder.DefineDynamicModule(assemblyName);

        var attribute = module.DefineType(
            $"{GeneratorAttributeNamespace}.{GeneratorAttributeName}", TypeAttributes.Public | TypeAttributes.Sealed, typeof(Attribute));
        var constructor = attribute.DefineDefaultConstructor(MethodAttributes.Public);
        attribute.CreateType();

        if (generatorType is not null)
        {
            var generator = module.DefineType(generatorType, TypeAttributes.Public | TypeAttributes.Sealed);
            generator.SetCustomAttribute(new CustomAttributeBuilder(constructor, []));
            generator.CreateType();
        }

        var path = Path.Combine(directory, $"{assemblyName}.{Guid.NewGuid():N}.dll");
        if (publicKey is null)
        {
            builder.Save(path);
            return path;
        }

        // An RSA public key blob is a 12-byte header, a 20-byte RSA header and the modulus, and
        // the signature is as long as the modulus.
        var metadata = builder.GenerateMetadata(out var il, out var fieldData);
        var pe = new ManagedPEBuilder(
            PEHeaderBuilder.CreateLibraryHeader(),
            new MetadataRootBuilder(metadata),
            il,
            fieldData,
            strongNameSignatureSize: publicKey.Length - 32,
            flags: CorFlags.ILOnly | CorFlags.StrongNameSigned);
        var image = new BlobBuilder();
        pe.Serialize(image);
        using var file = File.Create(path);
        image.WriteContentTo(file);
        return path;
    }

    /// <summary>The full public key in an assembly's metadata, as a public-signed spoof would copy it.</summary>
    private static byte[] PublicKeyOf(string path)
    {
        using var pe = new PEReader(File.OpenRead(path));
        var metadata = pe.GetMetadataReader();
        var key = metadata.GetBlobBytes(metadata.GetAssemblyDefinition().PublicKey);
        Assert.NotEmpty(key);
        return key;
    }
}
