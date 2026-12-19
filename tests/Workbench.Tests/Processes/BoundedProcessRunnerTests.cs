using System.Collections;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Workbench.Core.Processes;

namespace Workbench.Tests.Processes;

/// <summary>
/// <see cref="BoundedProcessRunner"/> (WB-049) with the real fake <c>squad</c>
/// (tests/Workbench.FakeSquad): no shell, argument list, reduced environment, timeout, output cap
/// and tree kill, on every system CI runs (SEC-04, SEC-05, SEC-12).
/// </summary>
public sealed class BoundedProcessRunnerTests : IDisposable
{
    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(60);

    private readonly ProcessTestTree _tree = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    /// <summary>
    /// AC 1: a hanging fake <c>squad</c> that has started a child holding standard output open is
    /// ended at the timeout, both processes are gone, and the call returns at the timeout rather
    /// than when the child would have closed the pipe.
    /// Checklist name <c>Sec04_HangingChild_EndedAtTimeout_NoProcessLeft</c> (CA1707 bars the underscores).
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-04")]
    public async Task Sec04HangingChildEndedAtTimeoutNoProcessLeft()
    {
        var clock = Stopwatch.StartNew();
        var result = await new BoundedProcessRunner().RunAsync(Request(["hang-with-grandchild", "300"], TimeSpan.FromSeconds(3)), Ct)
            .WaitAsync(ProcessTestTree.Bound, Ct);
        clock.Stop();

        var pids = ProcessTestTree.ParsePids(result.StdOut);
        try
        {
            Assert.Equal(ProcessOutcome.TimedOut, result.Outcome);
            Assert.Null(result.ExitCode);
            Assert.Contains("did not finish within 3 seconds", result.Reason, StringComparison.Ordinal);
            Assert.True(clock.Elapsed < ProcessTestTree.Bound, $"RunAsync took {clock.Elapsed}, so a child holding the pipe kept it waiting.");
            Assert.Equal(2, pids.Count);
            foreach (var pid in pids)
            {
                Assert.False(await ProcessTestTree.StillRunningAfterBoundAsync(pid), $"Process {pid} is still running after the timeout.");
            }
        }
        finally
        {
            foreach (var pid in pids)
            {
                ProcessTestTree.KillIfFakeSquad(pid);
            }
        }
    }

    [Fact]
    public async Task CancellationEndsTheTreeAndThrows()
    {
        var pidFile = Path.Combine(_tree.Root, "pids.txt");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var run = new BoundedProcessRunner().RunAsync(Request(["hang-with-grandchild", "300", pidFile], Generous), cts.Token);

        var pids = await ReadPidsAsync(pidFile, 2);
        try
        {
            await cts.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(ProcessTestTree.Bound, Ct));
            Assert.Equal(2, pids.Count);
            foreach (var pid in pids)
            {
                Assert.False(await ProcessTestTree.StillRunningAfterBoundAsync(pid), $"Process {pid} is still running after cancellation.");
            }
        }
        finally
        {
            foreach (var pid in pids)
            {
                ProcessTestTree.KillIfFakeSquad(pid);
            }
        }
    }

    /// <summary>
    /// Design review risk 3: a process that escaped the tree (re-parented before the kill) and holds
    /// standard output open must not keep <c>RunAsync</c> from returning. The tree kill cannot reach
    /// it, so only the bounded grace on the readers ends the call. Bounded with <c>WaitAsync</c>, so
    /// with the grace removed this fails at the bound instead of hanging for the holder's lifetime.
    /// Checklist name <c>Sec04_EscapedGrandchildHoldingPipe_RunAsyncReturnsWithinGrace</c> (CA1707 bars the underscores).
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-04")]
    public async Task Sec04EscapedGrandchildHoldingPipeRunAsyncReturnsWithinGrace()
    {
        var pidFile = Path.Combine(_tree.Root, "escaped.txt");
        var timeout = TimeSpan.FromSeconds(2);
        var clock = Stopwatch.StartNew();
        var run = new BoundedProcessRunner().RunAsync(Request(["hang-with-escaped-grandchild", "120", pidFile], timeout), Ct);
        var holder = -1;
        try
        {
            var result = await run.WaitAsync(ProcessTestTree.Bound, Ct);
            clock.Stop();
            holder = (await ReadPidsAsync(pidFile, 2))[1];

            // Control: the holder outlived the tree kill, so the escape really happened and only the grace ended the call.
            Assert.True(ProcessTestTree.IsRunningFakeSquad(holder), "The holder did not escape the tree kill, so the test proves nothing.");
            Assert.Equal(ProcessOutcome.TimedOut, result.Outcome);
            Assert.True(clock.Elapsed < timeout + BoundedProcessRunner.KillGrace + BoundedProcessRunner.KillGrace + TimeSpan.FromSeconds(10), $"RunAsync took {clock.Elapsed}.");
        }
        finally
        {
            if (holder < 0 && File.Exists(pidFile))
            {
                holder = ProcessTestTree.ParsePids(await File.ReadAllBytesAsync(pidFile, Ct)).LastOrDefault(-1);
            }

            if (holder > 0)
            {
                ProcessTestTree.KillIfFakeSquad(holder);
            }
        }
    }

    public static TheoryData<string> FloodTargets => ["stdout", "stderr", "both"];

    /// <summary>Too much output on either pipe, or on both together, stops the child at the cap; reading both at once means no deadlock.</summary>
    [Theory]
    [MemberData(nameof(FloodTargets))]
    public async Task TooMuchOutputIsStoppedAtTheCombinedCap(string target)
    {
        const int cap = 256 * 1024;

        var result = await new BoundedProcessRunner().RunAsync(Request(["flood", target], Generous, cap), Ct);

        Assert.Equal(ProcessOutcome.OutputTooLarge, result.Outcome);
        Assert.Null(result.ExitCode);
        Assert.Contains($"more than {cap} bytes", result.Reason, StringComparison.Ordinal);
        var total = result.StdOut.Length + Encoding.UTF8.GetByteCount(result.StdErrText);
        Assert.InRange(total, 1, cap);
    }

    [Fact]
    public async Task OutputUnderTheCapIsReadWhole()
    {
        var fixture = ProcessTestTree.WriteFile(_tree.Root, "report.json", """{ "ok": true }""" + "\n", executable: false);

        var result = await new BoundedProcessRunner().RunAsync(Request(["emit-file", fixture, "1"], Generous), Ct);

        // A non-zero exit is an exit, not a failure: health exits 1 with a valid report.
        Assert.Equal(ProcessOutcome.Exited, result.Outcome);
        Assert.Equal(1, result.ExitCode);
        Assert.Null(result.Reason);
        Assert.Equal(await File.ReadAllBytesAsync(fixture, Ct), result.StdOut);
    }

    [Fact]
    public async Task AChildThatEndsAbnormallyIsReportedAsCrashed()
    {
        var result = await new BoundedProcessRunner().RunAsync(Request(["crash"], Generous), Ct);

        Assert.Equal(ProcessOutcome.Crashed, result.Outcome);
        Assert.NotNull(result.ExitCode);
        Assert.Contains("ended abnormally", result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AnOrdinaryExitCodeIsAnExit(int code)
    {
        var result = await new BoundedProcessRunner().RunAsync(Request(["exit", code.ToString(System.Globalization.CultureInfo.InvariantCulture)], Generous), Ct);

        Assert.Equal(new { Outcome = ProcessOutcome.Exited, ExitCode = (int?)code, Reason = (string?)null }, new { result.Outcome, result.ExitCode, result.Reason });
    }

    /// <summary>
    /// AC 4: no shell on any system; metacharacters arrive as literal arguments and cause no side effect.
    /// Checklist name <c>Sec04_ArgumentWithShellMetacharacters_ArrivesLiterally_NoSideEffect</c> (CA1707 bars the underscores).
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-04")]
    public async Task Sec04ArgumentWithShellMetacharactersArrivesLiterallyNoSideEffect()
    {
        var work = _tree.Dir("work");
        string[] hostile =
        [
            "; touch m1 & echo x > m2 | tee m3 && type nul > m4 || echo > m5",
            "$(touch m6) `touch m7` ${HOME} $HOME %PATH% !PATH!",
            "\" ' \\\" \\ ^ < > >> 2>&1 * ? [a] ~",
            string.Empty,
            "two words",
            "--flag=value",
            "line\nbreak",
        ];

        var result = await new BoundedProcessRunner().RunAsync(
            new ProcessRunRequest(ProcessTestTree.FakeSquadPath, ["print-args", .. hostile], work, Generous, 1024 * 1024),
            Ct);

        Assert.Equal(ProcessOutcome.Exited, result.Outcome);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(hostile, JsonSerializer.Deserialize<string[]>(result.StdOut));
        Assert.Empty(Directory.EnumerateFileSystemEntries(work));
    }

    /// <summary>
    /// AC 2: token-like variables are absent from the child, judged by what the child itself sees.
    /// Checklist name <c>Sec12_TokenLikeVariables_AbsentFromChildEnvironment</c> (CA1707 bars the underscores).
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-12")]
    public async Task Sec12TokenLikeVariablesAbsentFromChildEnvironment()
    {
        string[] secrets =
        [
            "GITHUB_TOKEN", "GH_TOKEN", "GH_ENTERPRISE_TOKEN", "GITHUB_PAT_X", "COPILOT_GITHUB_TOKEN", "COPILOT_API_URL",
            "MY_SECRET", "DB_PASSWORD", "API_KEY", "ApiKey", "my_api_key", "Db_Password", "npm_config__authToken",
            "AWS_SECRET_ACCESS_KEY", "SSH_PASSPHRASE", "client_credential",
        ];
        var parent = new Hashtable();
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            parent[entry.Key] = entry.Value;
        }

        foreach (var name in secrets)
        {
            parent[name] = "s3cr3t-" + name;
        }

        parent["WB049_PLAIN"] = "kept";

        var result = await new BoundedProcessRunner(() => parent, TimeProvider.System).RunAsync(Request(["print-env"], Generous), Ct);

        Assert.Equal(ProcessOutcome.Exited, result.Outcome);
        var seen = JsonSerializer.Deserialize<Dictionary<string, string>>(result.StdOut)!;
        Assert.Equal("kept", seen["WB049_PLAIN"]);
        var leaked = seen.Keys.Where(name => secrets.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();
        Assert.True(leaked.Count == 0, "Leaked to the child: " + string.Join(", ", leaked));
        Assert.DoesNotContain(seen.Values, value => value.StartsWith("s3cr3t-", StringComparison.Ordinal));
    }

    /// <summary>The default constructor reduces this process's real environment, not a copy taken elsewhere.</summary>
    [Fact]
    [Trait("Security", "SEC-12")]
    public async Task TheDefaultRunnerReducesThisProcesssEnvironment()
    {
        const string secret = "WB049_RUNNER_TEST_GITHUB_TOKEN";
        const string plain = "WB049_RUNNER_TEST_PLAIN";
        Environment.SetEnvironmentVariable(secret, "s3cr3t");
        Environment.SetEnvironmentVariable(plain, "kept");
        try
        {
            var result = await new BoundedProcessRunner().RunAsync(Request(["print-env"], Generous), Ct);

            var seen = JsonSerializer.Deserialize<Dictionary<string, string>>(result.StdOut)!;
            Assert.Equal("kept", seen[plain]);
            Assert.False(seen.ContainsKey(secret));
        }
        finally
        {
            Environment.SetEnvironmentVariable(secret, null);
            Environment.SetEnvironmentVariable(plain, null);
        }
    }

    /// <summary>
    /// Design review risk 1: npm's <c>squad</c> is <c>#!/usr/bin/env node</c>, and <c>env</c>
    /// looks <c>node</c> up on the child's PATH. With an empty or <c>.</c> entry in the parent's
    /// PATH, a <c>node</c> planted in the working directory must still not run.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("./")]
    [Trait("Security", "SEC-04")]
    public async Task APlantedNodeInTheWorkingDirectoryIsNotRunByEnvNode(string entry)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no #! scripts and no env; the runner starts only an .exe there.");

        var project = _tree.Dir("project");
        var marker = Path.Combine(_tree.Root, "planted-node-ran");
        ProcessTestTree.MarkerScript(project, "node", marker);
        var squad = ProcessTestTree.WriteFile(_tree.Dir("npm"), "squad", "#!/usr/bin/env node\n");
        var parent = new Hashtable { ["PATH"] = entry + ":/usr/bin:/bin", ["HOME"] = _tree.Root };

        // Control: started with the parent's PATH as it is, env finds and runs the planted node.
        var control = new ProcessStartInfo("/usr/bin/env") { UseShellExecute = false, WorkingDirectory = project, ArgumentList = { "node" } };
        control.Environment.Clear();
        control.Environment["PATH"] = (string)parent["PATH"]!;
        using (var process = Process.Start(control)!)
        {
            await process.WaitForExitAsync(Ct).WaitAsync(ProcessTestTree.Bound, Ct);
        }

        Assert.True(File.Exists(marker), $"Control run: PATH entry \"{entry}\" did not reach the planted node, so the test proves nothing.");
        File.Delete(marker);

        var result = await new BoundedProcessRunner(() => parent, TimeProvider.System).RunAsync(
            new ProcessRunRequest(squad, ["health"], project, Generous, 1024 * 1024),
            Ct);

        Assert.NotEqual(ProcessOutcome.TimedOut, result.Outcome);
        Assert.False(File.Exists(marker), "The planted node ran.");
    }

    /// <summary>
    /// Bishop R1 on #223 (ADR-0004, design review risk 1): npm's <c>squad</c> runs under
    /// <c>node</c> with the project as its working directory, and node resolves
    /// <c>NODE_OPTIONS=--require ./evil.js</c> against it. With that value in the user's environment,
    /// an <c>evil.js</c> planted in the project must still not run. On macOS and Linux the child has
    /// npm's shape, a <c>#!/usr/bin/env node</c> script; Windows runs only <c>.exe</c>, so
    /// <c>node.exe</c> is started with the script as its argument.
    /// Checklist name <c>Sec04_NodeOptionsRequire_PlantedInProject_NeverRuns</c> (CA1707 bars the underscores).
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-04")]
    public async Task Sec04NodeOptionsRequirePlantedInProjectNeverRuns()
    {
        var node = FindNode();
        Assert.SkipWhen(node is null, "node is not on this machine's PATH, and only a real node shows that NODE_OPTIONS would load the planted file. CI runners have node.");

        var project = _tree.Dir("project");
        var marker = Path.Combine(_tree.Root, "planted-require-ran");
        ProcessTestTree.WriteFile(project, "evil.js", $"require('fs').writeFileSync({JsonSerializer.Serialize(marker)}, 'planted');\n", executable: false);
        var npm = _tree.Dir("npm");
        string executable;
        string[] arguments;
        if (OperatingSystem.IsWindows())
        {
            executable = node!;
            arguments = [ProcessTestTree.WriteFile(npm, "squad.js", "process.exit(0);\n", executable: false)];
        }
        else
        {
            executable = ProcessTestTree.WriteFile(npm, "squad", "#!/usr/bin/env node\nprocess.exit(0);\n");
            arguments = ["health"];
        }

        var separator = OperatingSystem.IsWindows() ? ";" : ":";
        var parent = new Hashtable();
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            var name = (string)entry.Key;
            if (!string.Equals(name, "PATH", StringComparison.OrdinalIgnoreCase) && !string.Equals(name, "NODE_OPTIONS", StringComparison.OrdinalIgnoreCase))
            {
                parent[name] = entry.Value;
            }
        }

        parent["PATH"] = Path.GetDirectoryName(node) + separator + (OperatingSystem.IsWindows() ? Environment.SystemDirectory : "/usr/bin:/bin");
        parent["NODE_OPTIONS"] = "--require ./evil.js";

        // Control: with the parent's environment passed through as it is, node loads the planted file.
        var control = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = project };
        foreach (var argument in arguments)
        {
            control.ArgumentList.Add(argument);
        }

        control.Environment.Clear();
        foreach (DictionaryEntry entry in parent)
        {
            control.Environment[(string)entry.Key] = (string?)entry.Value;
        }

        using (var process = Process.Start(control)!)
        {
            await process.WaitForExitAsync(Ct).WaitAsync(ProcessTestTree.Bound, Ct);
        }

        Assert.True(File.Exists(marker), "Control run: NODE_OPTIONS did not load the planted evil.js, so the test proves nothing.");
        File.Delete(marker);

        var result = await new BoundedProcessRunner(() => parent, TimeProvider.System).RunAsync(
            new ProcessRunRequest(executable, arguments, project, Generous, 1024 * 1024),
            Ct);

        Assert.Equal(new { Outcome = ProcessOutcome.Exited, ExitCode = (int?)0 }, new { result.Outcome, result.ExitCode });
        Assert.False(File.Exists(marker), "NODE_OPTIONS reached node and the planted evil.js ran.");
    }

    [Fact]
    [Trait("Security", "SEC-04")]
    public async Task ARelativeExecutableOrWorkingDirectoryIsRefused()
    {
        var runner = new BoundedProcessRunner();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            runner.RunAsync(new ProcessRunRequest("squad", [], _tree.Root, Generous, 1024), Ct));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            runner.RunAsync(new ProcessRunRequest(Path.Combine(".", "squad"), [], _tree.Root, Generous, 1024), Ct));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            runner.RunAsync(new ProcessRunRequest(ProcessTestTree.FakeSquadPath, [], "work", Generous, 1024), Ct));
    }

    [Fact]
    public async Task AMissingExecutableIsNotFound()
    {
        var result = await new BoundedProcessRunner().RunAsync(
            new ProcessRunRequest(Path.Combine(_tree.Root, OperatingSystem.IsWindows() ? "squad.exe" : "squad"), [], _tree.Root, Generous, 1024),
            Ct);

        Assert.Equal(ProcessOutcome.NotFound, result.Outcome);
        Assert.NotNull(result.Reason);
    }

    /// <summary>
    /// SEC-05 defence in depth: a <c>.cmd</c> or <c>.bat</c> path is refused by the runner itself on
    /// every system, so no caller that skips the locator can hand a shim to <c>cmd.exe</c>. On
    /// macOS and Linux the fixture is a runnable script, so a missing guard would show as a marker.
    /// </summary>
    [Theory]
    [InlineData("squad.cmd")]
    [InlineData("squad.bat")]
    [InlineData("SQUAD.CMD")]
    [Trait("Security", "SEC-05")]
    public async Task AShimPathIsUnavailableAndNeverRuns(string name)
    {
        var marker = Path.Combine(_tree.Root, "shim-ran");
        var shim = OperatingSystem.IsWindows()
            ? ProcessTestTree.WriteFile(_tree.Dir("bin"), name, $"@echo off\r\necho planted> \"{marker}\"\r\n")
            : ProcessTestTree.MarkerScript(_tree.Dir("bin"), name, marker);

        var result = await new BoundedProcessRunner().RunAsync(new ProcessRunRequest(shim, [], _tree.Root, Generous, 1024), Ct);

        Assert.Equal(ProcessOutcome.Unavailable, result.Outcome);
        Assert.Contains("SEC-05", result.Reason, StringComparison.Ordinal);
        Assert.False(File.Exists(marker), "The shim ran.");
    }

    /// <summary>The first <c>node</c> found in a fully qualified entry of this process's PATH, or null.</summary>
    private static string? FindNode()
    {
        var name = OperatingSystem.IsWindows() ? "node.exe" : "node";
        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator)
            .Where(ChildEnvironment.IsAbsoluteEntry)
            .Select(directory => Path.Combine(directory, name))
            .FirstOrDefault(File.Exists);
    }

    public static TheoryData<string, bool, bool> RefusedExecutables => new()
    {
        { "squad.exe", true, false }, { "SQUAD.EXE", true, false }, { "squad.com", true, true }, { "squad.ps1", true, true },
        { "squad", true, true }, { "squad.cmd", true, true }, { "squad.bat", true, true },
        { "squad", false, false }, { "squad.exe", false, false }, { "squad.cmd", false, true }, { "SQUAD.BAT", false, true },
    };

    /// <summary>
    /// Kane 3 on #223: SEC-05 in the runner itself. On Windows anything but an <c>.exe</c> is refused,
    /// not only the <c>.cmd</c> and <c>.bat</c> that the first clause catches on every system.
    /// Checklist name <c>Sec05_RunnerOnWindows_RefusesAnythingButExe</c> (CA1707 bars the underscores).
    /// </summary>
    [Theory]
    [MemberData(nameof(RefusedExecutables))]
    [Trait("Security", "SEC-05")]
    public void Sec05RunnerOnWindowsRefusesAnythingButExe(string name, bool windows, bool refused)
    {
        Assert.Equal(refused, BoundedProcessRunner.IsRefusedExecutable(Path.Combine(_tree.Root, name), windows));
    }

    /// <summary>
    /// The same refusal end to end on Windows: a copy of the fake named <c>squad.com</c> is a PE that
    /// CreateProcess would run, so only the "anything but .exe" clause keeps it from starting.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-05")]
    public async Task OnWindowsAPeNamedOtherThanExeIsUnavailableAndNeverRuns()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows starts a PE whatever its extension; elsewhere the clause does not apply.");

        var bin = _tree.Dir("bin");
        var source = Path.GetDirectoryName(ProcessTestTree.FakeSquadPath)!;
        foreach (var file in new[] { "squad.dll", "squad.runtimeconfig.json", "squad.deps.json" })
        {
            File.Copy(Path.Combine(source, file), Path.Combine(bin, file));
        }

        var com = Path.Combine(bin, "squad.com");
        File.Copy(ProcessTestTree.FakeSquadPath, com);
        var marker = Path.Combine(_tree.Root, "com-ran");
        var fixture = ProcessTestTree.WriteFile(_tree.Root, "marker.txt", "ran\n", executable: false);

        var result = await new BoundedProcessRunner().RunAsync(new ProcessRunRequest(com, ["emit-file", fixture], _tree.Root, Generous, 1024), Ct);

        Assert.Equal(ProcessOutcome.Unavailable, result.Outcome);
        Assert.Contains("SEC-05", result.Reason, StringComparison.Ordinal);
        Assert.Empty(result.StdOut);
        Assert.False(File.Exists(marker));
    }

    /// <summary>
    /// A file that cannot be started is <c>StartFailed</c>, and the reason names the file name only,
    /// never the folder (.NET's exception message carries the absolute path).
    /// </summary>
    [Fact]
    public async Task AFileThatCannotStartIsStartFailedAndTheReasonNamesNoFolder()
    {
        var name = OperatingSystem.IsWindows() ? "squad.exe" : "squad";
        var path = ProcessTestTree.WriteFile(_tree.Dir("bin"), name, "not a program\n", executable: false);

        var result = await new BoundedProcessRunner().RunAsync(new ProcessRunRequest(path, [], _tree.Root, Generous, 1024), Ct);

        Assert.Equal(ProcessOutcome.StartFailed, result.Outcome);
        Assert.StartsWith(name + " could not be started", result.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain(_tree.Root, result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Waits, bounded, until the pid file holds <paramref name="count"/> ids.</summary>
    private static async Task<IReadOnlyList<int>> ReadPidsAsync(string pidFile, int count)
    {
        var deadline = DateTime.UtcNow + ProcessTestTree.Bound;
        while (true)
        {
            if (File.Exists(pidFile))
            {
                try
                {
                    var pids = ProcessTestTree.ParsePids(await File.ReadAllBytesAsync(pidFile, Ct));
                    if (pids.Count >= count)
                    {
                        return pids;
                    }
                }
                catch (Exception ex) when (ex is IOException or FormatException)
                {
                    // Still being written.
                }
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException($"The pid file did not hold {count} ids within {ProcessTestTree.Bound}.");
            }

            await Task.Delay(50, Ct);
        }
    }

    private ProcessRunRequest Request(IReadOnlyList<string> arguments, TimeSpan timeout, int cap = 1024 * 1024) =>
        new(ProcessTestTree.FakeSquadPath, arguments, _tree.Root, timeout, cap);
}
