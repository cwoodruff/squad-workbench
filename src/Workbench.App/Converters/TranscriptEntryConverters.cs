using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Workbench.App.Sessions;
using Workbench.Core.Sessions;

namespace Workbench.App.Converters;

/// <summary>Converters that let the transcript row template style an entry by kind, with no code in the view.</summary>
internal static class TranscriptEntryConverters
{
    public static readonly IValueConverter Label = new EntryConverter(entry => TranscriptStyle.Label(entry));

    public static readonly IValueConverter Attribution = new EntryConverter(entry => TranscriptStyle.Attribution(entry));

    public static readonly IValueConverter HasAttribution = new EntryConverter(entry => TranscriptStyle.Attribution(entry) is not null);

    public static readonly IValueConverter AccessibleName = new EntryConverter(entry => TranscriptStyle.AccessibleName(entry));

    public static readonly IValueConverter Foreground = new EntryConverter(entry => TranscriptStyle.Foreground(entry));

    public static readonly IValueConverter Font = new EntryConverter(
        entry => TranscriptStyle.IsMonospace(entry) ? new FontFamily("Menlo, Consolas, Cascadia Mono, monospace") : FontFamily.Default);

    private sealed class EntryConverter(Func<TranscriptEntry, object?> map) : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is TranscriptEntry entry ? map(entry) : BindingOperations.DoNothing;

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
