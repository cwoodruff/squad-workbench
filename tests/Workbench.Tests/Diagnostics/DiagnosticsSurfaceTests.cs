using System.Reflection;
using System.Runtime.CompilerServices;
using Workbench.Core.Diagnostics;

namespace Workbench.Tests.Diagnostics;

/// <summary>
/// What the diagnostics code shows to other assemblies, and how its security tests are found.
/// </summary>
public sealed class DiagnosticsSurfaceTests
{
    /// <summary>
    /// M1 design review ruling G4: Core exposes <see cref="ILogLocation"/> so the App shell's
    /// "Open log folder" command (WB-029) can resolve it. Everything else in the sink stays internal,
    /// and the App gets no access to Core's internals.
    /// </summary>
    [Fact]
    public void LogLocationIsTheOnlyPublicDiagnosticsTypeAndTheAppSeesNoInternals()
    {
        var core = typeof(ILogLocation).Assembly;

        Assert.True(typeof(ILogLocation).IsPublic, "ILogLocation must be public so Workbench.App can resolve it (G4).");
        Assert.Equal(
            [typeof(ILogLocation)],
            core.GetExportedTypes().Where(type => type.Namespace == typeof(ILogLocation).Namespace));
        // Workbench.JournalWriter is WB-022's crash-test child process (#144), Workbench.Copilot.Tests
        // is WB-024's adapter test assembly; the App is never listed.
        Assert.Equal(
            ["Workbench.Copilot.Tests", "Workbench.JournalWriter", "Workbench.Tests"],
            core.GetCustomAttributes<InternalsVisibleToAttribute>().Select(attribute => attribute.AssemblyName).Order(StringComparer.Ordinal));
    }

    public static TheoryData<Type> SecurityTestClasses =>
    [
        typeof(SecretRedactorTests),
        typeof(SecretNamesTests),
        typeof(RollingFileLoggerRedactionTests),
    ];

    /// <summary>
    /// docs/security/checklist.md: every security test carries <c>[Trait("Security", "SEC-nn")]</c>
    /// so that <c>grep -r 'SEC-13' tests/</c> finds it. The log redaction tests prove SEC-13 (with
    /// NFR-10), including the checklist's token-masking test from WB-021's acceptance criteria.
    /// </summary>
    [Theory]
    [MemberData(nameof(SecurityTestClasses))]
    public void EveryLogSecurityTestCarriesTheSec13Trait(Type testClass)
    {
        var tests = testClass.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.GetCustomAttributes<FactAttribute>().Any())
            .ToList();

        Assert.NotEmpty(tests);
        Assert.All(tests, test => Assert.True(HasTrait(test, "Security", "SEC-13"), $"{testClass.Name}.{test.Name} has no SEC-13 trait."));
    }

    [Theory]
    [InlineData(typeof(RollingFileLoggerRedactionTests), nameof(RollingFileLoggerRedactionTests.Nfr10TokenLikeValuePassedThroughTheLoggerIsMasked))]
    [InlineData(typeof(RollingFileLoggerProviderTests), nameof(RollingFileLoggerProviderTests.LogFilesAreOwnerOnlyOnMacOSAndLinux))]
    [InlineData(typeof(RollingFileLoggerProviderTests), nameof(RollingFileLoggerProviderTests.ALongFieldIsCutAfterRedaction))]
    public void NamedSecurityTestCarriesTheSec13Trait(Type testClass, string testName)
    {
        var test = testClass.GetMethod(testName) ?? throw new InvalidOperationException($"{testClass.Name}.{testName} not found.");

        Assert.True(HasTrait(test, "Security", "SEC-13"), $"{testClass.Name}.{testName} has no SEC-13 trait.");
    }

    private static bool HasTrait(MethodInfo test, string name, string value) =>
        test.GetCustomAttributesData().Any(attribute =>
            attribute.AttributeType == typeof(TraitAttribute)
            && attribute.ConstructorArguments.Count == 2
            && (string?)attribute.ConstructorArguments[0].Value == name
            && (string?)attribute.ConstructorArguments[1].Value == value);
}
