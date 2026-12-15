using System.Diagnostics;
using Avalonia.Labs.Notifications;

namespace SpikeC;

// Every notification backend the spike tries. Each logs what it could observe.
internal static class Notifiers
{
    public static void Initialize()
    {
        var labs = NativeNotificationManager.Current;
        Log.Write($"labs: NativeNotificationManager.Current is {(labs is null ? "null (no backend registered)" : labs.GetType().FullName)}");
        if (labs is not null)
        {
            labs.NotificationCompleted += (_, e) =>
                Log.Write($"labs: NotificationCompleted id={e.NotificationId} activated={e.IsActivated} cancelled={e.IsCancelled} action={e.ActionTag}");
        }
    }

    public static void NotifyAll(string title, string body) => Notify("all", title, body);

    public static void Notify(string backend, string title, string body)
    {
        var all = backend == "all";
        if (all || backend == "labs") Try("labs", () => Labs(title, body));
        if (all || backend == "dn-apple") Try("dn-apple", () => DesktopNotificationsApple(title, body));
        if (OperatingSystem.IsMacOS())
        {
            if (all || backend == "un") Try("un", () => MacInterop.UNNotify(title, body));
            if (all || backend == "ns") Try("ns", () => MacInterop.NSUserNotify(title, body));
            if (all || backend == "osascript") Try("osascript", () => OsaScript(title, body));
        }
    }

    // H6 labs-only check: sends ONLY through Avalonia.Labs.Notifications. The native calls here are
    // read-only (settings and delivered list); nothing native is requested or sent.
    public static void LabsOnlyCheck()
    {
        Log.Write("check: ==== H6 labs-only check ====");
        if (OperatingSystem.IsMacOS()) MacInterop.UNReadState("BEFORE");
        Thread.Sleep(500);
        Try("labs", () => Labs("Spike C", "H6 labs-only check"));
        Log.Write("check: Labs Show() was called. WATCH THE SCREEN NOW: did a banner titled 'Spike C' appear?");
        Task.Delay(3000).ContinueWith(_ =>
        {
            if (OperatingSystem.IsMacOS()) MacInterop.UNReadState("AFTER");
            Thread.Sleep(1500);
            Log.Write("check: ==== end. Record: banner yes/no, permission BEFORE/AFTER, delivered count ====");
        });
    }

    private static void Try(string name, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            var first = ex.Message.Split('\n')[0];
            Log.Write($"{name}: threw {ex.GetType().FullName}: {first}");
        }
    }

    // Attempt 1: Avalonia.Labs.Notifications 12.2.0.
    private static void Labs(string title, string body)
    {
        var manager = NativeNotificationManager.Current;
        if (manager is null)
        {
            Log.Write("labs: no manager registered, nothing shown");
            return;
        }

        var notification = manager.CreateNotification(null);
        if (notification is null)
        {
            Log.Write("labs: CreateNotification returned null");
            return;
        }

        notification.Title = title;
        notification.Message = body;
        notification.Tag = "spike-c";
        notification.Show();
        Log.Write($"labs: Show() returned (id={notification.Id}). The library swallows a denied authorization; see 'un' for the system's answer.");
    }

    // Attempt 2: the DesktopNotifications family with its Apple package (DesktopNotifications.Apple 1.3.1).
    private static void DesktopNotificationsApple(string title, string body)
    {
        using var manager = new DesktopNotifications.Apple.AppleNotificationManager();
        manager.Initialize().GetAwaiter().GetResult();
        Log.Write($"dn-apple: Capabilities={manager.Capabilities}");
        manager.ShowNotification(new DesktopNotifications.Notification { Title = title, Body = body }).GetAwaiter().GetResult();
        Log.Write("dn-apple: ShowNotification returned");
    }

    // Fallback outside any library: ask the system's scripting host to post the notification.
    private static void OsaScript(string title, string body)
    {
        var psi = new ProcessStartInfo("/usr/bin/osascript")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        psi.ArgumentList.Add("-e");
        psi.ArgumentList.Add($"display notification \"{body}\" with title \"{title}\"");
        using var process = Process.Start(psi)!;
        process.WaitForExit(10_000);
        Log.Write($"osascript: exit={process.ExitCode} stderr='{process.StandardError.ReadToEnd().Trim()}'");
    }
}
