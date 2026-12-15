using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Workbench.App.Tray;

/// <summary>
/// Draws the tray icon. Spike C found that Avalonia's tray icon has no badge or text property, so
/// the pending count is drawn into the bitmap; more than nine shows "9+". The three states differ
/// in colour and in shape (idle a ring, running a disc, needs you a disc with the count), so colour
/// is not the only cue.
/// </summary>
internal static class TrayIconRenderer
{
    private const int Size = 64;

    /// <summary>The text drawn for <paramref name="pending"/>, or null when nothing is pending.</summary>
    public static string? CountText(int pending) =>
        pending <= 0 ? null : pending > 9 ? "9+" : pending.ToString(CultureInfo.InvariantCulture);

    /// <summary>Renders the icon for <paramref name="status"/>. Needs the Avalonia rendering platform.</summary>
    public static WindowIcon Render(TrayStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);

        using var bitmap = new RenderTargetBitmap(new PixelSize(Size, Size), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext())
        {
            var centre = new Point(Size / 2.0, Size / 2.0);
            switch (status.State)
            {
                case TrayState.Idle:
                    context.DrawEllipse(null, new Pen(Brushes.Gray, 8), centre, 24, 24);
                    break;
                case TrayState.Running:
                    context.DrawEllipse(Brushes.DodgerBlue, null, centre, 28, 28);
                    break;
                default:
                    context.DrawEllipse(Brushes.OrangeRed, null, centre, 30, 30);
                    if (CountText(status.Pending) is { } text)
                    {
                        var formatted = new FormattedText(
                            text,
                            CultureInfo.InvariantCulture,
                            FlowDirection.LeftToRight,
                            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold),
                            text.Length > 1 ? 32 : 40,
                            Brushes.White);
                        context.DrawText(formatted, new Point((Size - formatted.Width) / 2, (Size - formatted.Height) / 2));
                    }

                    break;
            }
        }

        var stream = new MemoryStream();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        stream.Position = 0;
        return new WindowIcon(stream);
    }
}
