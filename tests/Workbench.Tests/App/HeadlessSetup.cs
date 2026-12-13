using Avalonia;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;

[assembly: AssemblyFixture(typeof(Workbench.Tests.App.HeadlessSetup))]
[assembly: AvaloniaTestApplication(typeof(Workbench.Tests.App.HeadlessTestApp))]

namespace Workbench.Tests.App;

/// <summary>
/// The Avalonia headless session for the test assembly (M1 design review, WB-029), built on
/// Avalonia.Headless alone: Avalonia.Headless.XUnit is not named in spec 2.17. Every test that
/// touches Avalonia runs its body on the session's UI thread through <see cref="RunAsync"/>.
/// </summary>
/// <remarks>
/// The session is the assembly's shared one from <see cref="HeadlessUnitTestSession.GetOrStartForAssembly"/>,
/// the same entry point Avalonia's own xUnit and NUnit adapters use, and it is not disposed:
/// with Avalonia 12.2.1, <see cref="HeadlessUnitTestSession"/>.Dispose never returned once a
/// test had been dispatched, which hung the test process. Its loop runs on a background
/// thread, so the process still exits when the tests finish.
/// </remarks>
public sealed class HeadlessSetup
{
    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(HeadlessSetup).Assembly);

    /// <summary>Runs <paramref name="test"/> on the UI thread and waits for it.</summary>
    public Task RunAsync(Action test) => _session.Dispatch(test, TestContext.Current.CancellationToken);
}

/// <summary>
/// The application the headless session runs: the Fluent theme the app uses, drawn without
/// fonts or a GPU. The app's own <c>App</c> needs a host; the tests build one per test instead.
/// </summary>
public sealed class HeadlessTestApp : Application
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<HeadlessTestApp>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true });

    public override void Initialize() => Styles.Add(new FluentTheme());
}
