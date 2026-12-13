using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Workbench.Core.Journal;
using Workbench.Core.Sessions;
using Workbench.Core.Settings;

namespace Workbench.Tests.Journal;

/// <summary>
/// A disposable user-directory root under the temp folder, so a test never touches the real
/// profile, with the journal and the process record store over it.
/// </summary>
internal sealed class JournalTestRoot : IDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 12, 13, 9, 30, 0, TimeSpan.Zero);

    public JournalTestRoot()
    {
        Root = Directory.CreateTempSubdirectory("wb-journal-").FullName;
        Directories = UserDirectories.ForRoot(Root);
        Journal = new JsonlSessionJournal(Directories);
        Processes = new ProcessRecordStore(Directories);
    }

    public string Root { get; }

    public UserDirectories Directories { get; }

    public JsonlSessionJournal Journal { get; }

    public ProcessRecordStore Processes { get; }

    public static JournalHeader Header(SessionId id) =>
        new(id, T0, "/work/project", "/work", ProjectKind.Squad, "coordinator", "model-x");

    /// <summary>Every entry in the journal folder, by name, sorted.</summary>
    public IReadOnlyList<string> JournalFolderFiles() =>
        Directory.Exists(Directories.Journal)
            ? [.. Directory.EnumerateFileSystemEntries(Directories.Journal).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)]
            : [];

    /// <summary>
    /// Asserts that only the user can read <paramref name="path"/> and the journal folder: on Unix
    /// 0600 and 0700; on Windows no allow rule for anyone but the user, SYSTEM and Administrators
    /// (the inherited ACL of the user's profile, as in WB-020's <c>SavedFilesAreReadableOnlyByTheUser</c>).
    /// </summary>
    public void AssertOwnerOnly(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Empty(WindowsOthersWithAccess(new FileInfo(path).GetAccessControl()));
            Assert.Empty(WindowsOthersWithAccess(new DirectoryInfo(Directories.Journal).GetAccessControl()));
        }
        else
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(Directories.Journal));
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the temp folder is cleaned by the system eventually.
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
}
