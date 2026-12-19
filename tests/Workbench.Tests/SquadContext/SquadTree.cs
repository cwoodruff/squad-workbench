using System.Diagnostics;
using System.Net.Sockets;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// A disposable Squad project and, beside it, an outside folder holding sentinel content that no
/// Squad reader may ever return (WB-051, SEC-07).
/// </summary>
internal sealed class SquadTree : IDisposable
{
    /// <summary>Content that marks a file outside the accepted root.</summary>
    public const string Sentinel = "SENTINEL-OUTSIDE-ROOT-7f3c";

    private readonly string _base;

    public SquadTree()
    {
        _base = RealPath.Resolve(Directory.CreateTempSubdirectory("wb-squad-").FullName);
        Project = Directory.CreateDirectory(Path.Combine(_base, "project")).FullName;
        Outside = Directory.CreateDirectory(Path.Combine(_base, "outside")).FullName;
        File.WriteAllText(Path.Combine(Outside, "config.json"), $$"""{ "defaultModel": "{{Sentinel}}", "clients": ["{{Sentinel}}"] }""");
        File.WriteAllText(Path.Combine(Outside, "team.md"), Sentinel);
    }

    /// <summary>The project folder: the accepted root, as a real path.</summary>
    public string Project { get; }

    /// <summary>A folder outside the accepted root, with sentinel <c>config.json</c> and <c>team.md</c>.</summary>
    public string Outside { get; }

    /// <summary>The project's <c>.squad</c> path (not created).</summary>
    public string SquadPath => Path.Combine(Project, SquadRoot.SquadDirectoryName);

    /// <summary>The root a local project gets.</summary>
    public SquadRoot Root => SquadRoot.ForLocalProject(new ProjectInfo(Project, null, Core.Sessions.ProjectKind.Squad, Project));

    /// <summary>Creates <c>.squad</c> as a real folder and returns it.</summary>
    public string SquadDirectory() => Directory.CreateDirectory(SquadPath).FullName;

    /// <summary>Writes <c>.squad/&lt;name&gt;</c>.</summary>
    public string WriteSquadFile(string name, string content)
    {
        var path = Path.Combine(SquadDirectory(), name);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Creates a directory junction (Windows only), with <c>mklink /J</c>.</summary>
    public static void CreateJunction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", link, target },
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("cmd.exe did not start.");
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);
    }

    /// <summary>
    /// A FIFO on Unix; a Unix domain socket file on Windows, which has no FIFOs. The socket is
    /// returned because disposing it deletes its file.
    /// </summary>
    public static Socket? CreateSpecialFile(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                socket.Bind(new UnixDomainSocketEndPoint(path));
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        using var mkfifo = Process.Start(new ProcessStartInfo("mkfifo") { ArgumentList = { path }, UseShellExecute = false })
            ?? throw new InvalidOperationException("mkfifo did not start.");
        mkfifo.WaitForExit();
        Assert.Equal(0, mkfifo.ExitCode);
        return null;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_base, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the system cleans its temp folder eventually.
        }
        catch (UnauthorizedAccessException)
        {
            // As above.
        }
    }
}
