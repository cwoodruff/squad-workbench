using System.Diagnostics;
using Workbench.Core.Processes;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.Processes;

/// <summary>
/// <see cref="SquadCliLocator"/> (WB-049): absolute <c>PATH</c> entries only, real paths, a kind
/// for every file, and on Windows no shim (SEC-04, SEC-05).
/// </summary>
public sealed class SquadCliLocatorTests : IDisposable
{
    private static readonly byte[] PeHeader = [(byte)'M', (byte)'Z', 0x90, 0x00, 0x03, 0x00, 0x00, 0x00];

    private readonly ProcessTestTree _tree = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Separator => OperatingSystem.IsWindows() ? ";" : ":";

    public void Dispose() => _tree.Dispose();

    /// <summary>
    /// SEC-05 owning test. Windows rules run on every system (the locator takes them as a
    /// parameter); on Windows the same fixture is also run for real. The fake <c>squad.cmd</c>
    /// writes a marker if it runs; it must not run.
    /// Checklist name <c>Sec05_OnlyShimPresent_ReportsUnavailable</c> (CA1707 bars the underscores).
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-05")]
    public async Task Sec05OnlyShimPresentReportsUnavailable()
    {
        var bin = _tree.Dir("npm");
        var marker = Path.Combine(_tree.Dir("work"), "marker.txt");
        ProcessTestTree.WriteFile(bin, "squad.cmd", $"@echo off\r\necho planted> \"{marker}\"\r\n");
        ProcessTestTree.WriteFile(bin, "squad.ps1", $"Set-Content -Path '{marker}' -Value planted\n");
        ProcessTestTree.WriteFile(bin, "squad", $"#!/bin/sh\necho planted > '{marker}'\n");

        var locator = new SquadCliLocator(() => bin, windows: true, () => ".COM;.EXE;.BAT;.CMD;.VBS;.JS;.PS1");
        var location = locator.Locate();

        Assert.Equal(SquadCliStatus.Unavailable, location.Status);
        Assert.Equal(ExecutableKind.WindowsShim, location.Kind);
        Assert.Null(location.Path);
        Assert.Contains("SEC-05", location.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain(bin, location.Reason, StringComparison.OrdinalIgnoreCase);

        var result = await new SquadCliRunner(locator, new BoundedProcessRunner()).RunAsync(["health", "--json"], _tree.Root, Ct);

        Assert.Equal(ProcessOutcome.Unavailable, result.Outcome);
        Assert.Equal(location.Reason, result.Reason);
        Assert.Null(result.ExitCode);
        Assert.False(File.Exists(marker), "The shim ran.");

        if (OperatingSystem.IsWindows())
        {
            // Control: started the way a SEC-04-only caller would, Windows routes the .cmd through
            // cmd.exe and the marker appears. So the fixture would have shown a shim run above.
            var start = new ProcessStartInfo(Path.Combine(bin, "squad.cmd")) { UseShellExecute = false, CreateNoWindow = true };
            using (var control = Process.Start(start)!)
            {
                await control.WaitForExitAsync(Ct).WaitAsync(ProcessTestTree.Bound, Ct);
            }

            Assert.True(File.Exists(marker), "Control run: the shim fixture does not write its marker, so the test proves nothing.");
        }
    }

    [Fact]
    [Trait("Security", "SEC-05")]
    public void OnWindowsANativeSquadExeLaterOnPathIsChosenOverAnEarlierShim()
    {
        var npm = _tree.Dir("npm");
        var native = _tree.Dir("native");
        ProcessTestTree.WriteFile(npm, "squad.cmd", "@echo off\r\n");
        var exe = ProcessTestTree.WriteBytes(native, "squad.exe", PeHeader);

        var location = new SquadCliLocator(() => npm + ";" + native, windows: true, () => ".EXE;.CMD").Locate();

        Assert.Equal(new SquadCliLocation(SquadCliStatus.Found, exe, ExecutableKind.Native, null), location);
    }

    [Fact]
    [Trait("Security", "SEC-05")]
    public void OnWindowsASquadExeWithoutAPeHeaderIsUnavailable()
    {
        var bin = _tree.Dir("bin");
        ProcessTestTree.WriteFile(bin, "squad.exe", "#!/bin/sh\n");

        var location = new SquadCliLocator(() => bin, windows: true, () => ".EXE").Locate();

        Assert.Equal(SquadCliStatus.Unavailable, location.Status);
        Assert.Null(location.Path);
    }

    [Fact]
    [Trait("Security", "SEC-05")]
    public void OnWindowsAnExtensionFromPathExtIsTreatedAsAShim()
    {
        var bin = _tree.Dir("bin");
        ProcessTestTree.WriteFile(bin, "squad.vbs", "WScript.Echo 1\n");

        var location = new SquadCliLocator(() => bin, windows: true, () => ".EXE;.VBS").Locate();

        Assert.Equal(SquadCliStatus.Unavailable, location.Status);
        Assert.Equal(ExecutableKind.WindowsShim, location.Kind);
    }

    [Fact]
    public void NothingOnPathIsNotFound()
    {
        var empty = _tree.Dir("empty");

        Assert.Equal(SquadCliStatus.NotFound, new SquadCliLocator(() => empty, OperatingSystem.IsWindows(), () => ".EXE").Locate().Status);
        Assert.Equal(SquadCliStatus.NotFound, new SquadCliLocator(() => null, OperatingSystem.IsWindows(), () => null).Locate().Status);
    }

    [Fact]
    public void TheFakeSquadIsFoundAsANativeExecutableAtItsRealPath()
    {
        var directory = Path.GetDirectoryName(ProcessTestTree.FakeSquadPath)!;

        var location = new SquadCliLocator(() => directory, OperatingSystem.IsWindows(), () => ".EXE;.CMD").Locate();

        Assert.Equal(SquadCliStatus.Found, location.Status);
        Assert.Equal(ExecutableKind.Native, location.Kind);
        Assert.Equal(RealPath.Resolve(ProcessTestTree.FakeSquadPath), location.Path);
    }

    [Fact]
    public void OnMacOSAndLinuxALinkIsResolvedAndAShebangScriptIsFound()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "macOS and Linux rules (execute bits, #! scripts, links, FIFOs); the Windows rules have their own tests.");

        var lib = _tree.Dir("lib", "node_modules", "squad", "bin");
        var bin = _tree.Dir("bin");
        var script = ProcessTestTree.WriteFile(lib, "cli.js", "#!/usr/bin/env node\nconsole.log(1)\n");
        File.CreateSymbolicLink(Path.Combine(bin, "squad"), Path.Combine("..", "lib", "node_modules", "squad", "bin", "cli.js"));

        var location = new SquadCliLocator(() => bin, windows: false, () => null).Locate();

        Assert.Equal(new SquadCliLocation(SquadCliStatus.Found, script, ExecutableKind.ScriptWithShebang, null), location);
    }

    [Fact]
    public void OnMacOSAndLinuxAFileThatIsNotExecutableIsSkipped()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "macOS and Linux rules (execute bits, #! scripts, links, FIFOs); the Windows rules have their own tests.");

        var bin = _tree.Dir("bin");
        ProcessTestTree.WriteFile(bin, "squad", "#!/bin/sh\n", executable: false);

        Assert.Equal(SquadCliStatus.NotFound, new SquadCliLocator(() => bin, windows: false, () => null).Locate().Status);
    }

    [Fact]
    [Trait("Security", "SEC-04")]
    public void OnMacOSAndLinuxARelativeShebangInterpreterIsUnavailableAndTheSearchGoesOn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "macOS and Linux rules (execute bits, #! scripts, links, FIFOs); the Windows rules have their own tests.");

        // The kernel resolves "#!node" against the working directory, which is the project.
        var first = _tree.Dir("first");
        var second = _tree.Dir("second");
        ProcessTestTree.WriteFile(first, "squad", "#!node\n");

        var alone = new SquadCliLocator(() => first, windows: false, () => null).Locate();
        Assert.Equal(SquadCliStatus.Unavailable, alone.Status);
        Assert.Null(alone.Path);

        var good = ProcessTestTree.WriteFile(second, "squad", "#! /bin/sh -e\n");
        var location = new SquadCliLocator(() => first + ":" + second, windows: false, () => null).Locate();
        Assert.Equal(new SquadCliLocation(SquadCliStatus.Found, good, ExecutableKind.ScriptWithShebang, null), location);
    }

    [Fact]
    public void OnMacOSAndLinuxAFileThatIsNeitherBinaryNorScriptIsUnavailable()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "macOS and Linux rules (execute bits, #! scripts, links, FIFOs); the Windows rules have their own tests.");

        var bin = _tree.Dir("bin");
        ProcessTestTree.WriteFile(bin, "squad", "echo hi\n");

        var location = new SquadCliLocator(() => bin, windows: false, () => null).Locate();

        Assert.Equal(SquadCliStatus.Unavailable, location.Status);
        Assert.Equal(ExecutableKind.Other, location.Kind);
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task OnMacOSAndLinuxAFifoOrDirectoryNamedSquadIsSkippedWithoutBlocking()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "macOS and Linux rules (execute bits, #! scripts, links, FIFOs); the Windows rules have their own tests.");

        var fifoDir = _tree.Dir("fifo");
        var dirDir = _tree.Dir("dir");
        Directory.CreateDirectory(Path.Combine(dirDir, "squad"));
        using (var mkfifo = Process.Start(new ProcessStartInfo("/usr/bin/mkfifo") { ArgumentList = { Path.Combine(fifoDir, "squad") }, UseShellExecute = false })!)
        {
            await mkfifo.WaitForExitAsync(Ct);
            Assert.Equal(0, mkfifo.ExitCode);
        }

        File.SetUnixFileMode(Path.Combine(fifoDir, "squad"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var locate = Task.Run(() => new SquadCliLocator(() => fifoDir + ":" + dirDir, windows: false, () => null).Locate(), Ct);
        var done = await Task.WhenAny(locate, Task.Delay(ProcessTestTree.Bound, Ct));

        Assert.Same(locate, done);
        Assert.Equal(SquadCliStatus.NotFound, (await locate).Status);
    }
}

/// <summary>Tests that change the process's current directory; they run alone, after the parallel tests.</summary>
[CollectionDefinition(DisableParallelization = true)]
public sealed class SquadCliLocatorCurrentDirectoryGroup;

/// <summary>
/// SEC-04 owning test for the locator (AC 5, T-P2): a <c>squad</c> planted in the working
/// directory, reachable through an empty, <c>.</c> or relative <c>PATH</c> entry, is never chosen.
/// </summary>
[Collection(typeof(SquadCliLocatorCurrentDirectoryGroup))]
public sealed class SquadCliLocatorCurrentDirectoryTests : IDisposable
{
    private readonly ProcessTestTree _tree = new();

    public void Dispose() => _tree.Dispose();

    /// <summary>Checklist name <c>Sec04_Locator_ResolvesAbsolutePath_IgnoresWorkingDirectory</c> (CA1707 bars the underscores).</summary>
    [Fact]
    [Trait("Security", "SEC-04")]
    public void Sec04LocatorResolvesAbsolutePathIgnoresWorkingDirectory()
    {
        var project = _tree.Dir("project");
        var relative = _tree.Dir("project", "rel");
        var legitimate = _tree.Dir("legitimate");
        var planted = new[] { Plant(project), Plant(relative) };
        var expected = Plant(legitimate);
        var separator = OperatingSystem.IsWindows() ? ";" : ":";
        string[] plantable = ["", ".", "rel", "./rel", Path.Combine(".", "rel", "..", "rel")];

        var original = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(project);

            // Control: each plantable entry does reach a planted squad from this working directory,
            // so a locator that honoured them would return a planted file.
            foreach (var entry in plantable)
            {
                Assert.True(File.Exists(Path.Combine(entry, Path.GetFileName(planted[0]))), $"Entry \"{entry}\" does not reach a planted file.");
            }

            var withLegitimate = Locate(string.Join(separator, [.. plantable, legitimate]));
            Assert.Equal(SquadCliStatus.Found, withLegitimate.Status);
            Assert.Equal(expected, withLegitimate.Path);
            Assert.True(Path.IsPathFullyQualified(withLegitimate.Path!));
            Assert.DoesNotContain(withLegitimate.Path, planted);

            var plantedOnly = Locate(string.Join(separator, plantable));
            Assert.Equal(SquadCliStatus.NotFound, plantedOnly.Status);
            Assert.Null(plantedOnly.Path);

            // A PATH that is only a separator, or unset, finds nothing either.
            Assert.Equal(SquadCliStatus.NotFound, Locate(separator).Status);
            Assert.Equal(SquadCliStatus.NotFound, Locate(string.Empty).Status);
        }
        finally
        {
            Directory.SetCurrentDirectory(original);
        }
    }

    private static SquadCliLocation Locate(string path) =>
        new SquadCliLocator(() => path, OperatingSystem.IsWindows(), () => ".COM;.EXE;.BAT;.CMD").Locate();

    private static string Plant(string directory) =>
        OperatingSystem.IsWindows()
            ? ProcessTestTree.WriteBytes(directory, "squad.exe", [(byte)'M', (byte)'Z', 0x90, 0x00])
            : ProcessTestTree.WriteFile(directory, "squad", "#!/bin/sh\necho planted\n");
}
