using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Workbench.App.ViewModels.Squad;

namespace Workbench.App.Converters;

/// <summary>Converters for the Squad tab, so its views hold no code.</summary>
internal static class SquadConverters
{
    private static readonly IBrush GoodBrush = new ImmutableSolidColorBrush(Color.Parse("#1A7F37"));
    private static readonly IBrush NeutralBrush = new ImmutableSolidColorBrush(Color.Parse("#0969DA"));
    private static readonly IBrush AttentionBrush = new ImmutableSolidColorBrush(Color.Parse("#9A6700"));
    private static readonly IBrush BadBrush = new ImmutableSolidColorBrush(Color.Parse("#CF222E"));
    private static readonly IBrush MutedBrush = new ImmutableSolidColorBrush(Color.Parse("#6E7781"));
    private static readonly IBrush UnknownBrush = new ImmutableSolidColorBrush(Color.Parse("#8250DF"));

    /// <summary>The colour of a health status. Colour is never the only cue: the glyph and the words differ too.</summary>
    public static readonly IValueConverter ToneBrush = new FuncValueConverter<SquadTone, IBrush>(Brush);

    /// <summary>The monospace family documents are shown in, so whitespace and escapes line up.</summary>
    public static readonly FontFamily Monospace = new("Menlo, Consolas, Cascadia Mono, monospace");

    internal static IBrush Brush(SquadTone tone) => tone switch
    {
        SquadTone.Good => GoodBrush,
        SquadTone.Neutral => NeutralBrush,
        SquadTone.Attention => AttentionBrush,
        SquadTone.Bad => BadBrush,
        SquadTone.Muted => MutedBrush,
        _ => UnknownBrush,
    };
}
