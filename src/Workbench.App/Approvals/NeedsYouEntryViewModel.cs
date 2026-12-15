using CommunityToolkit.Mvvm.ComponentModel;
using Workbench.Core.Sessions;

namespace Workbench.App.Approvals;

/// <summary>One thing in the Needs you list: an approval card or a session awaiting input (WB-040).</summary>
internal abstract class NeedsYouEntryViewModel : ObservableObject
{
    /// <summary>The session it belongs to.</summary>
    public required SessionId SessionId { get; init; }

    /// <summary>The project the session works in: the last folder of its working directory.</summary>
    public required string Project { get; init; }

    /// <summary>The full working directory, shown as it is (control characters made visible).</summary>
    public required string ProjectPath { get; init; }

    /// <summary>When it began waiting.</summary>
    public required DateTimeOffset Since { get; init; }
}
