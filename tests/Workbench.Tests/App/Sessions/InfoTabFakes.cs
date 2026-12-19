using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.Threading;
using Workbench.App.ViewModels;
using Workbench.Core.Runtime;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.App.Sessions;

/// <summary>A git context reader that answers with <see cref="Result"/> and records the folders it was asked about.</summary>
internal sealed class FakeGitContextReader : IGitContextReader
{
    private readonly List<string> _asked = [];
    private readonly Lock _gate = new();

    public GitContext? Result { get; set; }

    /// <summary>When set, <see cref="Read"/> throws this instead of answering.</summary>
    public Exception? Throws { get; set; }

    public IReadOnlyList<string> Asked
    {
        get
        {
            lock (_gate)
            {
                return [.. _asked];
            }
        }
    }

    public GitContext? Read(string workingDirectory)
    {
        lock (_gate)
        {
            _asked.Add(workingDirectory);
        }

        if (Throws is { } exception)
        {
            throw exception;
        }

        return Result;
    }
}

/// <summary>Builds Info tab view models for screen tests.</summary>
internal static class InfoTabs
{
    public static SessionRuntimeDescription Runtime { get; } = new("Test runtime", RuntimeCapabilities.None);

    public static InfoTabViewModel For(
        IUiDispatcher ui,
        IGitContextReader? git = null,
        IFolderLauncher? launcher = null,
        ErrorSurface? errors = null,
        SessionRuntimeDescription? runtime = null) =>
        new(git ?? new FakeGitContextReader(), runtime ?? Runtime, launcher ?? new RecordingFolderLauncher(), errors ?? new ErrorSurface(), ui);
}
