using System.Runtime.InteropServices;
using Riftway;
using Riftway.Cef;

/// <summary>GetNormalBounds across Maximize and Unmaximize: the bounds from before the maximize, however the platform
/// animates into it. The calls are the API's own, so this proves the bookkeeping, not a click on the zoom button.</summary>
static class NormalBoundsChecks
{
    internal const string Name = "normal-bounds";

    internal delegate void CheckFn(string name, bool pass, object? detail = null);

    internal static async Task RunAsync(CheckFn check, TimeSpan step)
    {
        // Well inside the work area: a window that fills it counts as maximized from the start.
        var area = Screen.GetPrimaryDisplay().WorkArea;
        var window = new BrowserWindow(new BrowserWindowOptions
        {
            Title = "Riftway normal bounds test", X = area.X + 40, Y = area.Y + 40, Width = area.Width * 3 / 4, Height = area.Height * 3 / 4, BackgroundColor = "#FFFF00",
        });
        _ = window.LoadUrl("data:text/html,<body style='margin:0;background:%23FFFF00'></body>");
        await Task.Delay(1500);
        var placed = window.GetBounds();
        check("normal bounds: a normal window reports its own bounds", window.GetNormalBounds() == placed, $"{window.GetNormalBounds()} vs {placed}");

        // Given a window maximized from those bounds, long enough ago for any animation to have ended.
        window.Maximize();
        var maximized = Wait(() => window.IsMaximized, step);
        await Task.Delay(1500);
        var filled = window.GetBounds();
        check("normal bounds: Maximize leaves them at the bounds from before it", maximized && filled != placed && window.GetNormalBounds() == placed,
            $"maximized={maximized} bounds={filled} normal={window.GetNormalBounds()} expected={placed}");

        // A second Maximize changes nothing: the window is already there.
        window.Maximize();
        await Task.Delay(500);
        check("normal bounds: a second Maximize keeps them", window.IsMaximized && window.GetNormalBounds() == placed, $"normal={window.GetNormalBounds()} expected={placed}");

        window.Unmaximize();
        var restored = Wait(() => !window.IsMaximized && window.GetBounds() == placed, step);
        await Task.Delay(1500);
        check("normal bounds: Unmaximize returns the window to them", restored && window.GetBounds() == placed && window.GetNormalBounds() == placed,
            $"maximized={window.IsMaximized} bounds={window.GetBounds()} normal={window.GetNormalBounds()} expected={placed}");

        // A move while normal is followed, so the next maximize remembers the new place.
        var moved = new Rectangle(placed.X + 30, placed.Y + 20, placed.Width - 120, placed.Height - 80);
        window.SetBounds(moved);
        Wait(() => window.GetBounds() == moved, step);
        window.Maximize();
        maximized = Wait(() => window.IsMaximized, step);
        await Task.Delay(1500);
        check("normal bounds: a maximize after a move remembers the moved bounds", maximized && window.GetNormalBounds() == moved, $"normal={window.GetNormalBounds()} expected={moved}");

        if (OperatingSystem.IsMacOS())
        {
            window.Unmaximize();
            Wait(() => !window.IsMaximized && window.GetBounds() == moved, step);
            await Task.Delay(1500);

            // AppKit's own zoom, as the green button and a title bar double click do it: Riftway's Maximize is not called.
            var handle = window.GetNativeWindowHandle();
            CefThread.InvokeOnUi(() => Zoom(handle));
            maximized = Wait(() => window.IsMaximized, step);
            await Task.Delay(1500);
            check("normal bounds: a zoom Riftway did not start leaves them at the bounds from before it", maximized && window.GetNormalBounds() == moved,
                $"maximized={maximized} bounds={window.GetBounds()} normal={window.GetNormalBounds()} expected={moved}");

            CefThread.InvokeOnUi(() => Zoom(handle));
            restored = Wait(() => !window.IsMaximized && window.GetBounds() == moved, step);
            await Task.Delay(1500);
            check("normal bounds: the unzoom returns the window to them", restored && window.GetNormalBounds() == moved,
                $"maximized={window.IsMaximized} bounds={window.GetBounds()} normal={window.GetNormalBounds()} expected={moved}");

            // A resize that settled, then AppKit's own minimize: no bounds change comes with it, and Riftway's Minimize is not called.
            var settled = new Rectangle(moved.X + 20, moved.Y + 10, moved.Width - 50, moved.Height - 50);
            window.SetBounds(settled);
            Wait(() => window.GetBounds() == settled, step);
            await Task.Delay(1500);
            CefThread.InvokeOnUi(() => Send(handle, "miniaturize:"));
            var minimized = Wait(() => window.IsMinimized, step);
            await Task.Delay(500);
            check("normal bounds: a settled resize is remembered through a minimize Riftway did not start", minimized && window.GetNormalBounds() == settled,
                $"minimized={minimized} normal={window.GetNormalBounds()} expected={settled}");
            window.Restore();
            Wait(() => !window.IsMinimized, step);
        }

        window.Destroy();
    }

    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    private static readonly nint s_msgSend = OperatingSystem.IsMacOS() ? NativeLibrary.GetExport(NativeLibrary.Load(ObjC), "objc_msgSend") : 0;

    private static bool Zoom(nint contentView) => Send(contentView, "zoom:");

    // [[view window] action:nil]
    private static unsafe bool Send(nint contentView, string action)
    {
        var nsWindow = ((delegate* unmanaged<nint, nint, nint>)s_msgSend)(contentView, sel_registerName("window"));
        ((delegate* unmanaged<nint, nint, nint, void>)s_msgSend)(nsWindow, sel_registerName(action), 0);
        return true;
    }

    [DllImport(ObjC, CharSet = CharSet.Ansi)] private static extern nint sel_registerName(string name);

    private static bool Wait(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            Thread.Sleep(50);
        }
        return condition();
    }
}
