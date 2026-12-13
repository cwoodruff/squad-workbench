using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Workbench.Core.Settings;

namespace Workbench.Tests.Settings;

/// <summary>
/// Loading, validating and saving <c>settings.json</c> (WB-020). The acceptance criterion "a
/// corrupt settings file does not stop the app and is preserved as a backup" is
/// <see cref="ACorruptFileIsKeptAsABackupAndTheDefaultsApply"/>.
/// </summary>
public sealed class SettingsStoreTests : IDisposable
{
    private readonly SettingsTestRoot _root = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _root.Dispose();

    [Fact]
    public void TheFileIsSettingsJsonInTheSettingsDirectory()
    {
        using var store = _root.CreateStore();

        Assert.Equal(Path.Combine(_root.Directories.Settings, "settings.json"), store.FilePath);
    }

    [Fact]
    public async Task AMissingFileGivesTheDefaultsAndCreatesNothing()
    {
        using var store = _root.CreateStore();

        var result = await store.LoadAsync(Ct);

        Assert.Equal(SettingsLoadOutcome.Missing, result.Outcome);
        Assert.Equal(WorkbenchSettings.Defaults, result.Settings);
        Assert.Equal(WorkbenchSettings.Defaults, store.Current);
        Assert.False(Directory.Exists(_root.Directories.Settings));
    }

    [Fact]
    public async Task AValidFileIsLoaded()
    {
        _root.WriteSettingsFile("""
            {
              "schemaVersion": 1,
              "sessionLimit": 2,
              "startAtLogin": true,
              "notifications": false,
              "followExternalSquadState": true,
              "denyAfterTimeout": "00:10:00",
              "logLevel": "Warning"
            }
            """);
        using var store = _root.CreateStore();

        var result = await store.LoadAsync(Ct);

        Assert.Equal(SettingsLoadOutcome.Loaded, result.Outcome);
        Assert.Equal(
            new WorkbenchSettings
            {
                SessionLimit = 2,
                StartAtLogin = true,
                Notifications = false,
                FollowExternalSquadState = true,
                DenyAfterTimeout = TimeSpan.FromMinutes(10),
                LogLevel = LogLevel.Warning,
            },
            store.Current);
        Assert.Null(result.BackupPath);
    }

    public static TheoryData<string, string> CorruptFiles => new()
    {
        { "not JSON", "this is { not json" },
        { "truncated", """{ "sessionLimit": 2""" },
        { "empty", string.Empty },
        { "null", "null" },
        { "an array", "[1, 2]" },
        { "an unknown property", """{ "sessionLimit": 2, "approveAll": true }""" },
        { "a wrong type", """{ "sessionLimit": "many" }""" },
        { "an out-of-range value", """{ "sessionLimit": 1000 }""" },
        { "an unknown log level", """{ "logLevel": "Chatty" }""" },
        { "a deny-after of zero", """{ "denyAfterTimeout": "00:00:00" }""" },
        { "a newer schema", """{ "schemaVersion": 2 }""" },
        { "too large", "{ \"sessionLimit\": 2" + new string(' ', SettingsStore.MaxFileBytes) + "}" },
    };

    [Theory]
    [MemberData(nameof(CorruptFiles))]
    public async Task ACorruptFileIsKeptAsABackupAndTheDefaultsApply(string description, string content)
    {
        _root.WriteSettingsFile(content);
        using var store = _root.CreateStore();

        var result = await store.LoadAsync(Ct);

        Assert.True(result.Outcome == SettingsLoadOutcome.RecoveredFromCorrupt, $"{description}: {result.Outcome}");
        Assert.Equal(WorkbenchSettings.Defaults, result.Settings);
        Assert.Equal(WorkbenchSettings.Defaults, store.Current);
        Assert.False(string.IsNullOrEmpty(result.Problem));

        var expectedBackup = _root.SettingsFile + ".corrupt-20260101T090000000Z";
        Assert.Equal(expectedBackup, result.BackupPath);
        Assert.Equal(content, await File.ReadAllTextAsync(expectedBackup, Ct));
        Assert.Equal(["settings.json.corrupt-20260101T090000000Z"], _root.SettingsFolderFiles());
    }

    [Fact]
    public async Task AFileWithANonUtf8ByteIsCorrupt()
    {
        Directory.CreateDirectory(_root.Directories.Settings);
        byte[] content = [.. "{ \"sessionLimit\": \""u8, 0xFF, .. "\" }"u8];
        await File.WriteAllBytesAsync(_root.SettingsFile, content, Ct);
        using var store = _root.CreateStore();

        var result = await store.LoadAsync(Ct);

        Assert.Equal(SettingsLoadOutcome.RecoveredFromCorrupt, result.Outcome);
        Assert.Equal(content, await File.ReadAllBytesAsync(result.BackupPath!, Ct));
    }

    [Fact]
    public async Task BackupsAtTheSameInstantDoNotOverwriteEachOther()
    {
        using var store = _root.CreateStore();

        _root.WriteSettingsFile("first");
        var first = await store.LoadAsync(Ct);
        _root.WriteSettingsFile("second");
        var second = await store.LoadAsync(Ct);

        Assert.NotEqual(first.BackupPath, second.BackupPath);
        Assert.Equal("first", await File.ReadAllTextAsync(first.BackupPath!, Ct));
        Assert.Equal("second", await File.ReadAllTextAsync(second.BackupPath!, Ct));
        Assert.Equal(
            ["settings.json.corrupt-20260101T090000000Z", "settings.json.corrupt-20260101T090000000Z-1"],
            _root.SettingsFolderFiles());
    }

    [Fact]
    public async Task TheBackupSurvivesTheNextSave()
    {
        _root.WriteSettingsFile("garbage");
        using var store = _root.CreateStore();
        var result = await store.LoadAsync(Ct);

        await store.SaveAsync(WorkbenchSettings.Defaults with { SessionLimit = 3 }, Ct);

        Assert.Equal("garbage", await File.ReadAllTextAsync(result.BackupPath!, Ct));
        Assert.Equal(["settings.json", "settings.json.corrupt-20260101T090000000Z"], _root.SettingsFolderFiles());
    }

    /// <summary>The options monitor reads <see cref="ISettingsStore.Current"/> first; that path must not throw either.</summary>
    [Fact]
    public void CurrentBeforeLoadAlsoRecoversFromACorruptFile()
    {
        _root.WriteSettingsFile("{{{");
        using var store = _root.CreateStore();

        Assert.Equal(WorkbenchSettings.Defaults, store.Current);
        Assert.Equal(["settings.json.corrupt-20260101T090000000Z"], _root.SettingsFolderFiles());
    }

    [Fact]
    public void CurrentBeforeLoadReadsAValidFile()
    {
        _root.WriteSettingsFile("""{ "sessionLimit": 9 }""");
        using var store = _root.CreateStore();

        Assert.Equal(9, store.Current.SessionLimit);
    }

    [Fact]
    public async Task AnUnreadableFileGivesTheDefaultsWithoutThrowing()
    {
        // A directory where the file should be: opening it fails on every system.
        Directory.CreateDirectory(_root.SettingsFile);
        using var store = _root.CreateStore();

        var result = await store.LoadAsync(Ct);

        Assert.Equal(SettingsLoadOutcome.Unreadable, result.Outcome);
        Assert.Equal(WorkbenchSettings.Defaults, result.Settings);
        Assert.True(Directory.Exists(_root.SettingsFile), "the unreadable entry is left alone");
    }

    [Fact]
    public async Task SaveThenLoadRoundTrips()
    {
        var settings = new WorkbenchSettings
        {
            SessionLimit = 6,
            StartAtLogin = true,
            Notifications = false,
            FollowExternalSquadState = true,
            DenyAfterTimeout = TimeSpan.FromMinutes(30),
            LogLevel = LogLevel.Trace,
        };

        using (var writer = _root.CreateStore())
        {
            await writer.SaveAsync(settings, Ct);
            Assert.Equal(settings, writer.Current);
        }

        using var reader = _root.CreateStore();
        var result = await reader.LoadAsync(Ct);

        Assert.Equal(SettingsLoadOutcome.Loaded, result.Outcome);
        Assert.Equal(settings, result.Settings);
    }

    [Fact]
    public async Task SaveLeavesOnlyTheSettingsFile()
    {
        using var store = _root.CreateStore();

        await store.SaveAsync(WorkbenchSettings.Defaults, Ct);
        await store.SaveAsync(WorkbenchSettings.Defaults with { SessionLimit = 5 }, Ct);

        Assert.Equal(["settings.json"], _root.SettingsFolderFiles());
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(_root.SettingsFile, Ct));
        Assert.Equal(5, json.RootElement.GetProperty("sessionLimit").GetInt32());
        Assert.Equal(1, json.RootElement.GetProperty("schemaVersion").GetInt32());
    }

    [Fact]
    public async Task SaveRefusesInvalidSettingsAndKeepsTheFile()
    {
        using var store = _root.CreateStore();
        await store.SaveAsync(WorkbenchSettings.Defaults with { SessionLimit = 2 }, Ct);
        var before = await File.ReadAllBytesAsync(_root.SettingsFile, Ct);

        var error = await Assert.ThrowsAsync<ArgumentException>(
            () => store.SaveAsync(WorkbenchSettings.Defaults with { SessionLimit = 0 }, Ct));

        Assert.Contains("SessionLimit", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, await File.ReadAllBytesAsync(_root.SettingsFile, Ct));
        Assert.Equal(2, store.Current.SessionLimit);
        Assert.Equal(["settings.json"], _root.SettingsFolderFiles());
    }

    /// <summary>
    /// A save that fails mid-way leaves the old file intact and no temporary file behind. The
    /// rename cannot happen because the target is a non-empty directory.
    /// </summary>
    [Fact]
    public async Task AFailedSaveLeavesNoTemporaryFile()
    {
        Directory.CreateDirectory(Path.Combine(_root.SettingsFile, "blocker"));
        using var store = _root.CreateStore();

        await Assert.ThrowsAnyAsync<Exception>(() => store.SaveAsync(WorkbenchSettings.Defaults, Ct));

        Assert.Equal(["settings.json"], _root.SettingsFolderFiles());
        Assert.True(Directory.Exists(_root.SettingsFile));
    }

    /// <summary>
    /// On Unix the file is 0600 and its folder 0700. On Windows the store sets no ACL of its own,
    /// so the file keeps the inherited ACL of the user's profile; the test asserts that it
    /// allows access only to the current user, SYSTEM and the Administrators group.
    /// </summary>
    [Fact]
    public async Task SavedFilesAreReadableOnlyByTheUser()
    {
        using var store = _root.CreateStore();

        await store.SaveAsync(WorkbenchSettings.Defaults, Ct);

        if (OperatingSystem.IsWindows())
        {
            Assert.Empty(WindowsOthersWithAccess(new FileInfo(_root.SettingsFile).GetAccessControl()));
            Assert.Empty(WindowsOthersWithAccess(new DirectoryInfo(_root.Directories.Settings).GetAccessControl()));
        }
        else
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(_root.SettingsFile));
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(_root.Directories.Settings));
        }
    }

    /// <summary>Every identity other than the user, SYSTEM and Administrators that an allow rule grants anything.</summary>
    [SupportedOSPlatform("windows")]
    private static List<string> WindowsOthersWithAccess(FileSystemSecurity security)
    {
        using var user = WindowsIdentity.GetCurrent();
        SecurityIdentifier[] allowed =
        [
            user.User!,
            new(WellKnownSidType.LocalSystemSid, null),
            new(WellKnownSidType.BuiltinAdministratorsSid, null),
        ];

        return
        [
            .. security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Where(rule => rule.AccessControlType == AccessControlType.Allow)
                .Where(rule => !allowed.Contains(rule.IdentityReference))
                .Select(rule => $"{rule.IdentityReference.Value}: {rule.FileSystemRights}"),
        ];
    }

    [Fact]
    public async Task EveryLoadAndSaveFiresTheChangeToken()
    {
        using var store = _root.CreateStore();

        var beforeLoad = _root.Changes.GetChangeToken();
        await store.LoadAsync(Ct);
        Assert.True(beforeLoad.HasChanged);

        var beforeSave = _root.Changes.GetChangeToken();
        Assert.False(beforeSave.HasChanged);
        await store.SaveAsync(WorkbenchSettings.Defaults with { Notifications = false }, Ct);
        Assert.True(beforeSave.HasChanged);
    }

    [Fact]
    public async Task ConcurrentSavesLeaveOneCompleteFile()
    {
        using var store = _root.CreateStore();

        await Task.WhenAll(Enumerable.Range(1, 16).Select(limit =>
            store.SaveAsync(WorkbenchSettings.Defaults with { SessionLimit = limit }, Ct)));

        Assert.Equal(["settings.json"], _root.SettingsFolderFiles());
        using var reader = _root.CreateStore();
        var result = await reader.LoadAsync(Ct);
        Assert.Equal(SettingsLoadOutcome.Loaded, result.Outcome);
        Assert.InRange(result.Settings.SessionLimit, 1, 16);
    }
}
