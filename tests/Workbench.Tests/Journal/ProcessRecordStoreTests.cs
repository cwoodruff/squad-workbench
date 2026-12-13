using System.Diagnostics;
using System.Text.Json;
using Workbench.Core.Journal;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Journal;

/// <summary>
/// The process records of the journal (WB-022, FR-24, NFR-05). The acceptance criterion "process
/// records are present while a session runs and absent after a clean stop" is
/// <see cref="TheRecordIsPresentWhileTheProcessesRunAndAbsentAfterACleanStop"/>.
/// </summary>
public sealed class ProcessRecordStoreTests : IDisposable
{
    private readonly JournalTestRoot _root = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _root.Dispose();

    /// <summary>
    /// Real processes: the fake agent and its child (WB-013). Their record is written when they
    /// start and cleared once the clean stop has ended them. Wiring this into the session host is
    /// WB-026 and WB-027; this proves the store's half of the contract with live process ids.
    /// </summary>
    [Fact]
    public async Task TheRecordIsPresentWhileTheProcessesRunAndAbsentAfterACleanStop()
    {
        var id = SessionId.New();
        await using var agent = await FakeAgentProcess.StartAsync(FakeAgentProcess.DefaultLifetime, Ct);

        var processes = agent.ProcessIds.Select(pid => ProcessRecord.TryCapture(pid) ?? throw new InvalidOperationException($"{pid} is not running.")).ToList();
        _root.Processes.Write(id, processes);

        var running = Assert.Single(_root.Processes.ReadAll().Records);
        Assert.Equal(id, running.SessionId);
        Assert.Equal(agent.ProcessIds, running.Processes.Select(process => process.Pid));
        foreach (var process in running.Processes)
        {
            using var live = Process.GetProcessById(process.Pid);
            Assert.Equal(live.StartTime.ToUniversalTime(), process.StartTimeUtc.UtcDateTime);
            Assert.Equal(TimeSpan.Zero, process.StartTimeUtc.Offset);
        }

        Assert.True(File.Exists(_root.Processes.PathOf(id)));

        await agent.KillTreeAsync();
        _root.Processes.Clear(id);

        Assert.Null(_root.Processes.Read(id));
        Assert.Empty(_root.Processes.ReadAll().Records);
        Assert.False(File.Exists(_root.Processes.PathOf(id)));
        Assert.DoesNotContain(_root.JournalFolderFiles(), name => name.EndsWith(".processes.json", StringComparison.Ordinal));
    }

    [Fact]
    public void AWriteReplacesTheRecordAndReadsBackExactly()
    {
        var id = SessionId.New();
        ProcessRecord first = new(101, JournalTestRoot.T0, "/usr/bin/agent");
        ProcessRecord second = new(202, JournalTestRoot.T0.AddTicks(1), null);

        _root.Processes.Write(id, [first]);
        _root.Processes.Write(id, [first, second]);

        var record = _root.Processes.Read(id);
        Assert.NotNull(record);
        Assert.Equal([first, second], record.Processes);
        Assert.DoesNotContain(_root.JournalFolderFiles(), name => name.Contains(".tmp-", StringComparison.Ordinal));
    }

    [Fact]
    public void AnEmptyRecordStillMarksTheSessionAsRunning()
    {
        var id = SessionId.New();

        _root.Processes.Write(id, []);

        Assert.Empty(Assert.Single(_root.Processes.ReadAll().Records).Processes);
    }

    [Fact]
    public void StartTimesAreStoredInUtc()
    {
        var id = SessionId.New();
        var local = new DateTimeOffset(2026, 12, 13, 4, 30, 0, TimeSpan.FromHours(-5));

        _root.Processes.Write(id, [new ProcessRecord(7, local, null)]);

        var stored = Assert.Single(_root.Processes.Read(id)!.Processes);
        Assert.Equal(local, stored.StartTimeUtc);
        Assert.Equal(TimeSpan.Zero, stored.StartTimeUtc.Offset);
        using var file = JsonDocument.Parse(File.ReadAllText(_root.Processes.PathOf(id)));
        Assert.Equal(
            "2026-12-13T09:30:00.0000000+00:00",
            file.RootElement.GetProperty("processes")[0].GetProperty("startTimeUtc").GetString());
    }

    [Fact]
    public void ClearingARecordThatDoesNotExistDoesNothing()
    {
        _root.Processes.Clear(SessionId.New());

        Directory.CreateDirectory(_root.Directories.Journal);
        _root.Processes.Clear(SessionId.New());
    }

    [Fact]
    public void TheRecordNamesItsFormatAndVersionAndTheVersionIsCheckedOnRead()
    {
        var id = SessionId.New();
        _root.Processes.Write(id, [new ProcessRecord(7, JournalTestRoot.T0, null)]);
        var path = _root.Processes.PathOf(id);
        var content = File.ReadAllText(path);
        Assert.Contains("\"format\": \"squad-workbench.processes\"", content, StringComparison.Ordinal);
        Assert.Contains("\"version\": 1", content, StringComparison.Ordinal);

        File.WriteAllText(path, content.Replace("\"version\": 1", "\"version\": 2", StringComparison.Ordinal));

        var exception = Assert.Throws<JournalFormatException>(() => _root.Processes.Read(id));
        Assert.Equal(JournalProblem.UnsupportedVersion, exception.Problem);
    }

    [Theory]
    [InlineData("not json", "Corrupt")]
    [InlineData("{\"format\":\"other\",\"version\":1}", "NotAJournal")]
    [InlineData("{\"format\":\"squad-workbench.processes\"}", "NotAJournal")]
    [InlineData("{\"format\":\"squad-workbench.processes\",\"version\":1,\"sessionId\":\"SESSION\",\"processes\":[{\"pid\":0,\"startTimeUtc\":\"2026-12-13T09:30:00.0000000+00:00\",\"executablePath\":null}]}", "Corrupt")]
    [InlineData("{\"format\":\"squad-workbench.processes\",\"version\":1,\"sessionId\":\"SESSION\",\"processes\":[{\"pid\":3}]}", "Corrupt")]
    [InlineData("{\"format\":\"squad-workbench.processes\",\"version\":1,\"sessionId\":\"SESSION\",\"processes\":[],\"extra\":1}", "Corrupt")]
    [InlineData("{\"format\":\"squad-workbench.processes\",\"version\":1,\"sessionId\":\"00000000-0000-0000-0000-000000000001\",\"processes\":[]}", "Corrupt")]
    public void AnUnreadableRecordIsReportedByReadAllAndKept(string content, string problem)
    {
        var good = SessionId.New();
        var bad = SessionId.New();
        _root.Processes.Write(good, [new ProcessRecord(7, JournalTestRoot.T0, null)]);
        var badPath = _root.Processes.PathOf(bad);
        File.WriteAllText(badPath, content.Replace("SESSION", bad.Value.ToString("D"), StringComparison.Ordinal));

        var scan = _root.Processes.ReadAll();

        Assert.Equal(good, Assert.Single(scan.Records).SessionId);
        var unreadable = Assert.Single(scan.Unreadable);
        Assert.Equal(badPath, unreadable.Path);
        Assert.Equal(problem, unreadable.Problem.ToString());
        Assert.True(File.Exists(badPath));
    }

    [Fact]
    public void ReadAllIgnoresFilesThatAreNotProcessRecords()
    {
        var id = SessionId.New();
        _root.Processes.Write(id, []);
        using (_root.Journal.Create(JournalTestRoot.Header(id)))
        {
        }

        File.WriteAllText(Path.Combine(_root.Directories.Journal, "notes.processes.json"), "x");
        File.WriteAllText(Path.Combine(_root.Directories.Journal, Guid.NewGuid().ToString("D") + ".processes.json.tmp-0123"), "x");

        var scan = _root.Processes.ReadAll();
        Assert.Equal(id, Assert.Single(scan.Records).SessionId);
        Assert.Empty(scan.Unreadable);
    }

    [Fact]
    public void ReadAllIsEmptyBeforeTheJournalFolderExists()
    {
        var scan = _root.Processes.ReadAll();

        Assert.Empty(scan.Records);
        Assert.Empty(scan.Unreadable);
    }

    [Fact]
    public void ProcessRecordsAreReadableOnlyByTheUser()
    {
        var id = SessionId.New();

        _root.Processes.Write(id, [new ProcessRecord(7, JournalTestRoot.T0, null)]);

        _root.AssertOwnerOnly(_root.Processes.PathOf(id));
    }

    [Fact]
    public async Task CaptureRecordsARunningProcessAndNothingForOneThatHasExited()
    {
        var self = ProcessRecord.TryCapture(Environment.ProcessId);
        Assert.NotNull(self);
        Assert.Equal(Environment.ProcessId, self.Pid);
        using (var current = Process.GetCurrentProcess())
        {
            Assert.Equal(current.StartTime.ToUniversalTime(), self.StartTimeUtc.UtcDateTime);
        }

        int exitedPid;
        await using (var agent = await FakeAgentProcess.StartAsync(FakeAgentProcess.DefaultLifetime, Ct))
        {
            exitedPid = agent.AgentId;
            await agent.KillTreeAsync();
        }

        Assert.Null(ProcessRecord.TryCapture(exitedPid));
    }
}
