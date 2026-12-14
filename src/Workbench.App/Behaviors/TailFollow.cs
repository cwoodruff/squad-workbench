using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Workbench.App.Behaviors;

/// <summary>
/// Keeps a list scrolled to its end while the user is there and lets go when they scroll up
/// (WB-033). Attach with <c>TailFollow.IsEnabled="True"</c> and bind <c>TailFollow.IsFollowing</c>
/// two ways. It lives outside the views, which hold no logic.
/// </summary>
public static class TailFollow
{
    private const double Slack = 2;

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ListBox, bool>("IsEnabled", typeof(TailFollow));

    public static readonly AttachedProperty<bool> IsFollowingProperty =
        AvaloniaProperty.RegisterAttached<ListBox, bool>("IsFollowing", typeof(TailFollow), defaultValue: true, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    static TailFollow()
    {
        IsEnabledProperty.Changed.AddClassHandler<ListBox>(OnEnabledChanged);
        IsFollowingProperty.Changed.AddClassHandler<ListBox>(OnFollowingChanged);
    }

    public static bool GetIsEnabled(ListBox element) => element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(ListBox element, bool value) => element.SetValue(IsEnabledProperty, value);

    public static bool GetIsFollowing(ListBox element) => element.GetValue(IsFollowingProperty);

    public static void SetIsFollowing(ListBox element, bool value) => element.SetValue(IsFollowingProperty, value);

    private static void OnEnabledChanged(ListBox list, AvaloniaPropertyChangedEventArgs e)
    {
        list.RemoveHandler(ScrollViewer.ScrollChangedEvent, OnScrollChanged);
        if (e.GetNewValue<bool>())
        {
            list.AddHandler(ScrollViewer.ScrollChangedEvent, OnScrollChanged);
        }
    }

    private static void OnFollowingChanged(ListBox list, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.GetNewValue<bool>() && GetIsEnabled(list))
        {
            ScrollToEndLater(list);
        }
    }

    private static void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is not ListBox list || e.Source is not ScrollViewer viewer)
        {
            return;
        }

        var atBottom = viewer.Offset.Y + viewer.Viewport.Height >= viewer.Extent.Height - Slack;
        var following = GetIsFollowing(list);

        if (e.OffsetDelta.Y < 0 && !atBottom)
        {
            // The user scrolled up.
            if (following)
            {
                SetIsFollowing(list, false);
            }
        }
        else if (e.OffsetDelta.Y > 0 && atBottom)
        {
            // The user (or we) reached the end.
            if (!following)
            {
                SetIsFollowing(list, true);
            }
        }
        else if (following && e.ExtentDelta.Y > 0 && !atBottom)
        {
            // New entries below the view while following: go to them.
            ScrollToEndLater(list);
        }
    }

    private static void ScrollToEndLater(ListBox list) =>
        Dispatcher.UIThread.Post(() => (list.Scroll as ScrollViewer)?.ScrollToEnd(), DispatcherPriority.Loaded);
}
