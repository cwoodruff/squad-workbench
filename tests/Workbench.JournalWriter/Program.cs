using System.Diagnostics;
using System.Globalization;
using Workbench.Core.Journal;
using Workbench.Core.Processes;
using Workbench.Core.Sessions;
using Workbench.Core.Settings;

// Test support for WB-022, not product code.
//
//   Workbench.JournalWriter <root> <session id> <text chars> <max entries>
//
// Creates the journal of <session id> under UserDirectories.ForRoot(<root>) with the product
// writer, writes a process record for itself, then appends transcript entries 0, 1, 2, ... as fast
// as it can, printing each sequence number once its append has returned. It never completes the
// journal: the test kills it in the middle of a write. After <max entries> entries it stops
// appending and waits to be killed, so a test host that is slow to kill it (a loaded machine, a
// busy thread pool) cannot let the journal grow past the size the reader accepts: unbounded, a
// writer of 64 KB entries passes JournalFormat.MaxJournalBytes in well under a second. It exits by
// itself after five minutes, so a failed test cannot leave it running for long.
//
// Entry n has the text EntryText(n, <text chars>); JournalCrashTests computes the same text.
//
//   Workbench.JournalWriter kill-tree <pid>
//
// Test support for ProcessTreeTests (#238): asks ProcessTree.Kill to end the tree of <pid>, which
// the test makes an ancestor of this process, prints "refused" or "ended" and exits.

const int UsageError = 2;

if (args is ["kill-tree", var pidText])
{
    if (!int.TryParse(pidText, NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
    {
        await Console.Error.WriteLineAsync("usage: Workbench.JournalWriter kill-tree <pid>");
        return UsageError;
    }

    using var target = Process.GetProcessById(pid);
    try
    {
        ProcessTree.Kill(target);
        Console.Out.WriteLine("ended");
    }
    catch (InvalidOperationException)
    {
        Console.Out.WriteLine("refused");
    }

    Console.Out.Flush();
    return 0;
}

if (args.Length != 4
    || !Path.IsPathFullyQualified(args[0])
    || !Guid.TryParseExact(args[1], "D", out var guid) || guid == Guid.Empty
    || !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var textChars)
    || textChars is < 0 or > 1_000_000
    || !long.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out var maxEntries)
    || maxEntries < 1)
{
    await Console.Error.WriteLineAsync("usage: Workbench.JournalWriter <absolute root> <session guid> <text chars 0-1000000> <max entries 1+>");
    return UsageError;
}

var directories = UserDirectories.ForRoot(args[0]);
var sessionId = new SessionId(guid);
var started = DateTimeOffset.UtcNow;

new ProcessRecordStore(directories).Write(
    sessionId,
    [ProcessRecord.TryCapture(Environment.ProcessId) ?? throw new InvalidOperationException("Cannot record this process.")]);

using var writer = new JsonlSessionJournal(directories).Create(
    new JournalHeader(sessionId, started, args[0], RepositoryRoot: null, ProjectKind.Plain, RequestedAgent: null, Model: null));
writer.AppendState(new SessionStatusChanged(sessionId, SessionStatus.Starting, SessionStatus.Running, DateTimeOffset.UtcNow, Reason: null, ExitReason: null));

var deadline = started + TimeSpan.FromMinutes(5);
for (long sequence = 0; sequence < maxEntries && DateTimeOffset.UtcNow < deadline; sequence++)
{
    writer.AppendEntry(new TranscriptEntry(sequence, DateTimeOffset.UtcNow, TranscriptEntryKind.Assistant, EntryText(sequence, textChars)));
    Console.Out.WriteLine(sequence.ToString(CultureInfo.InvariantCulture));
    Console.Out.Flush();
}

// The budget is spent: wait for the kill without touching the journal again.
var remaining = deadline - DateTimeOffset.UtcNow;
if (remaining > TimeSpan.Zero)
{
    await Task.Delay(remaining);
}

return 0;

// Quotes, a non-ASCII character and a backslash, so the escaping is exercised too.
static string EntryText(long sequence, int textChars) =>
    string.Create(CultureInfo.InvariantCulture, $"entry {sequence} \"é\\ ") + new string('x', textChars);
