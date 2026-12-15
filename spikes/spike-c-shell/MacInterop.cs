using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SpikeC;

// Attempt 3: native code. Calls UserNotifications (UNUserNotificationCenter) and the deprecated
// NSUserNotificationCenter through the Objective-C runtime, with no third-party package.
// Also lists this process's own windows (CGWindowList) so the tray's status item window and the
// main window's on-screen state can be observed without a screenshot.
[SupportedOSPlatform("macos")]
internal static unsafe class MacInterop
{
    private const string ObjC = "/usr/lib/libobjc.dylib";
    private const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr self, IntPtr sel);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr self, IntPtr sel, IntPtr a);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr self, IntPtr sel, IntPtr a, IntPtr b);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr self, IntPtr sel, IntPtr a, IntPtr b, IntPtr c);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr SendNint(IntPtr self, IntPtr sel, nint a, IntPtr b);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint SendRetNint(IntPtr self, IntPtr sel);

    [DllImport(CF)] private static extern IntPtr CFBundleGetMainBundle();
    [DllImport(CF)] private static extern IntPtr CFBundleGetIdentifier(IntPtr bundle);
    [DllImport(CF)] private static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string s, uint encoding);
    [DllImport(CF)] private static extern nint CFStringGetLength(IntPtr s);
    [DllImport(CF)] private static extern bool CFStringGetCString(IntPtr s, byte* buffer, nint size, uint encoding);
    [DllImport(CF)] private static extern nint CFArrayGetCount(IntPtr array);
    [DllImport(CF)] private static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);
    [DllImport(CF)] private static extern IntPtr CFDictionaryGetValue(IntPtr dict, IntPtr key);
    [DllImport(CF)] private static extern bool CFNumberGetValue(IntPtr number, int type, void* value);
    [DllImport(CF)] private static extern bool CFBooleanGetValue(IntPtr b);
    [DllImport(CF)] private static extern void CFRelease(IntPtr o);
    [DllImport(CG)] private static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);
    [DllImport(CG)] private static extern bool CGRectMakeWithDictionaryRepresentation(IntPtr dict, CGRect* rect);

    [DllImport("libSystem.dylib")] private static extern IntPtr dlopen(string path, int mode);
    [DllImport("libSystem.dylib")] private static extern IntPtr dlsym(IntPtr handle, string symbol);

    private const uint Utf8 = 0x08000100;

    [StructLayout(LayoutKind.Sequential)]
    private struct CGRect { public double X, Y, W, H; }

    // Minimal global Objective-C block, enough for completion handlers.
    [StructLayout(LayoutKind.Sequential)]
    private struct BlockDescriptor { public nuint Reserved; public nuint Size; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlockLiteral { public IntPtr Isa; public int Flags; public int Reserved; public IntPtr Invoke; public BlockDescriptor* Descriptor; }

    private static IntPtr MakeGlobalBlock(IntPtr invoke)
    {
        var lib = dlopen("/usr/lib/libSystem.dylib", 1);
        var descriptor = (BlockDescriptor*)NativeMemory.AllocZeroed((nuint)sizeof(BlockDescriptor));
        descriptor->Size = (nuint)sizeof(BlockLiteral);
        var block = (BlockLiteral*)NativeMemory.AllocZeroed((nuint)sizeof(BlockLiteral));
        block->Isa = dlsym(lib, "_NSConcreteGlobalBlock");
        block->Flags = 1 << 28; // BLOCK_IS_GLOBAL: copies are no-ops, memory is never freed (spike only).
        block->Invoke = invoke;
        block->Descriptor = descriptor;
        return (IntPtr)block;
    }

    private static readonly Lazy<IntPtr> AuthBlock = new(() => MakeGlobalBlock((IntPtr)(delegate* unmanaged<IntPtr, byte, IntPtr, void>)&OnAuthorization));
    private static readonly Lazy<IntPtr> AddBlock = new(() => MakeGlobalBlock((IntPtr)(delegate* unmanaged<IntPtr, IntPtr, void>)&OnAdded));
    private static readonly Lazy<IntPtr> SettingsBlock = new(() => MakeGlobalBlock((IntPtr)(delegate* unmanaged<IntPtr, IntPtr, void>)&OnSettings));
    private static readonly Lazy<IntPtr> DeliveredBlock = new(() => MakeGlobalBlock((IntPtr)(delegate* unmanaged<IntPtr, IntPtr, void>)&OnDelivered));

    private static string _pendingTitle = "";
    private static string _pendingBody = "";

    public static string? MainBundleIdentifier()
    {
        var bundle = CFBundleGetMainBundle();
        if (bundle == IntPtr.Zero)
        {
            return null;
        }

        var id = CFBundleGetIdentifier(bundle);
        return id == IntPtr.Zero ? null : CFToString(id);
    }

    private static IntPtr Sel(string name) => sel_registerName(name);

    private static IntPtr NSString(string s) => CFStringCreateWithCString(IntPtr.Zero, s, Utf8);

    private static string? CFToString(IntPtr s)
    {
        if (s == IntPtr.Zero)
        {
            return null;
        }

        var size = CFStringGetLength(s) * 4 + 1;
        var buffer = stackalloc byte[(int)size];
        return CFStringGetCString(s, buffer, size, Utf8) ? Marshal.PtrToStringUTF8((IntPtr)buffer) : null;
    }

    private static string DescribeError(IntPtr error)
    {
        if (error == IntPtr.Zero)
        {
            return "none";
        }

        var domain = CFToString(Send(error, Sel("domain")));
        var code = SendRetNint(error, Sel("code"));
        var text = CFToString(Send(error, Sel("localizedDescription")));
        return $"{domain} code={code} '{text}'";
    }

    // --- UNUserNotificationCenter -------------------------------------------------------------

    public static void UNNotify(string title, string body)
    {
        var id = MainBundleIdentifier();
        if (id is null)
        {
            // [UNUserNotificationCenter currentNotificationCenter] raises an Objective-C exception
            // (and the process aborts) when there is no main bundle, so the spike does not call it.
            Log.Write("un: skipped, no main bundle identifier (process is not inside a .app bundle)");
            return;
        }

        dlopen("/System/Library/Frameworks/UserNotifications.framework/UserNotifications", 1);
        _pendingTitle = title;
        _pendingBody = body;
        var center = Center();
        Log.Write($"un: center=0x{center:x} bundle={id}; requesting authorization (alert|sound|badge)");
        SendNint(center, Sel("requestAuthorizationWithOptions:completionHandler:"), 7, AuthBlock.Value);
    }

    // Read-only (used by the H6 labs-only check): asks for the notification settings and the delivered
    // list. It never calls requestAuthorization and never adds a request, so it cannot send or prompt.
    public static void UNReadState(string label)
    {
        if (MainBundleIdentifier() is null)
        {
            Log.Write($"check: {label}: no main bundle identifier, the app is not inside a .app bundle");
            return;
        }

        dlopen("/System/Library/Frameworks/UserNotifications.framework/UserNotifications", 1);
        _stateLabel = label;
        var center = Center();
        Send(center, Sel("getNotificationSettingsWithCompletionHandler:"), SettingsBlock.Value);
        Send(center, Sel("getDeliveredNotificationsWithCompletionHandler:"), DeliveredBlock.Value);
    }

    private static string _stateLabel = "";

    private static IntPtr Center() =>
        Send(objc_getClass("UNUserNotificationCenter"), Sel("currentNotificationCenter"));

    [UnmanagedCallersOnly]
    private static void OnAuthorization(IntPtr block, byte granted, IntPtr error)
    {
        Log.Write($"un: authorization granted={granted != 0} error={DescribeError(error)}");
        var center = Center();
        Send(center, Sel("getNotificationSettingsWithCompletionHandler:"), SettingsBlock.Value);
        if (granted == 0)
        {
            return;
        }

        var content = Send(Send(objc_getClass("UNMutableNotificationContent"), Sel("alloc")), Sel("init"));
        Send(content, Sel("setTitle:"), NSString(_pendingTitle));
        Send(content, Sel("setBody:"), NSString(_pendingBody));
        var request = Send(objc_getClass("UNNotificationRequest"), Sel("requestWithIdentifier:content:trigger:"),
            NSString("spike-c-" + Environment.TickCount64), content, IntPtr.Zero);
        Send(center, Sel("addNotificationRequest:withCompletionHandler:"), request, AddBlock.Value);
    }

    [UnmanagedCallersOnly]
    private static void OnSettings(IntPtr block, IntPtr settings)
    {
        // UNAuthorizationStatus: 0 notDetermined, 1 denied, 2 authorized, 3 provisional.
        // UNAlertStyle: 0 none, 1 banner, 2 alert. UNNotificationSetting: 0 notSupported, 1 disabled, 2 enabled.
        var status = SendRetNint(settings, Sel("authorizationStatus"));
        var alertStyle = SendRetNint(settings, Sel("alertStyle"));
        var badge = SendRetNint(settings, Sel("badgeSetting"));
        var center = SendRetNint(settings, Sel("notificationCenterSetting"));
        var meaning = status switch { 0 => "NOT DETERMINED (never allowed or denied)", 1 => "DENIED", 2 => "ALLOWED", 3 => "PROVISIONAL", _ => "unknown" };
        Log.Write($"check: {_stateLabel} permission = {meaning}");
        Log.Write($"un: settings authorizationStatus={status} alertStyle={alertStyle} badgeSetting={badge} notificationCenterSetting={center}");
    }

    [UnmanagedCallersOnly]
    private static void OnAdded(IntPtr block, IntPtr error)
    {
        Log.Write($"un: addNotificationRequest completed error={DescribeError(error)}");
        Send(Center(), Sel("getDeliveredNotificationsWithCompletionHandler:"), DeliveredBlock.Value);
    }

    [UnmanagedCallersOnly]
    private static void OnDelivered(IntPtr block, IntPtr array)
    {
        Log.Write($"check: {_stateLabel} delivered notifications in Notification Center = {SendRetNint(array, Sel("count"))}");
        Log.Write($"un: delivered notifications now in Notification Center = {SendRetNint(array, Sel("count"))}");
    }

    // --- NSUserNotificationCenter (deprecated since macOS 11) ----------------------------------

    public static void NSUserNotify(string title, string body)
    {
        var center = Send(objc_getClass("NSUserNotificationCenter"), Sel("defaultUserNotificationCenter"));
        if (center == IntPtr.Zero)
        {
            Log.Write("ns: defaultUserNotificationCenter returned nil");
            return;
        }

        var note = Send(Send(objc_getClass("NSUserNotification"), Sel("alloc")), Sel("init"));
        Send(note, Sel("setTitle:"), NSString(title));
        Send(note, Sel("setInformativeText:"), NSString(body));
        Send(center, Sel("deliverNotification:"), note);
        var delivered = SendRetNint(Send(center, Sel("deliveredNotifications")), Sel("count"));
        Log.Write($"ns: deliverNotification returned; deliveredNotifications.count={delivered}");
    }

    // --- Own windows ---------------------------------------------------------------------------

    public static void LogOwnWindows()
    {
        // kCGWindowListOptionAll = 0. Owner PID, layer, bounds and on-screen flag need no screen
        // recording permission; window titles do, so they are not read.
        var list = CGWindowListCopyWindowInfo(0, 0);
        if (list == IntPtr.Zero)
        {
            Log.Write("windows: CGWindowListCopyWindowInfo returned NULL");
            return;
        }

        var cg = dlopen(CG, 1);
        IntPtr Key(string name) => *(IntPtr*)dlsym(cg, name);
        var pidKey = Key("kCGWindowOwnerPID");
        var layerKey = Key("kCGWindowLayer");
        var boundsKey = Key("kCGWindowBounds");
        var onscreenKey = Key("kCGWindowIsOnscreen");
        var numberKey = Key("kCGWindowNumber");

        var pid = Environment.ProcessId;
        var count = CFArrayGetCount(list);
        var found = 0;
        for (nint i = 0; i < count; i++)
        {
            var dict = CFArrayGetValueAtIndex(list, i);
            int ownerPid = 0, layer = 0, number = 0;
            CFNumberGetValue(CFDictionaryGetValue(dict, pidKey), 3 /* kCFNumberSInt32Type */, &ownerPid);
            if (ownerPid != pid)
            {
                continue;
            }

            CFNumberGetValue(CFDictionaryGetValue(dict, layerKey), 3, &layer);
            CFNumberGetValue(CFDictionaryGetValue(dict, numberKey), 3, &number);
            var onscreenRef = CFDictionaryGetValue(dict, onscreenKey);
            var onscreen = onscreenRef != IntPtr.Zero && CFBooleanGetValue(onscreenRef);
            CGRect rect;
            CGRectMakeWithDictionaryRepresentation(CFDictionaryGetValue(dict, boundsKey), &rect);
            var kind = layer == 25 ? "status item (menu bar, kCGStatusWindowLevel)" : layer == 0 ? "normal window" : "other";
            Log.Write($"windows: #{number} layer={layer} ({kind}) onscreen={onscreen} bounds={rect.X},{rect.Y} {rect.W}x{rect.H}");
            found++;
        }

        CFRelease(list);
        Log.Write($"windows: {found} window(s) owned by pid {pid}");
    }
}
