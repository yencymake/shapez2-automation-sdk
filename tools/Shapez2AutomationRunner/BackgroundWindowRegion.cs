using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Shapez2AutomationRunner;

internal sealed class BackgroundWindowRegion : IDisposable
{
    private const int EmptyRegion = 1;
    private nint window;
    private uint owner;
    private nint originalRegion;
    private bool originalEnabled;
    private bool regionApplied;
    private bool enabledStateCaptured;

    internal nint Window => window;

    internal bool TryProtect(Process game)
    {
        if (window != 0)
        {
            if (owner != game.Id || !StillOwnsWindow()) throw new InvalidOperationException("The Unity startup window changed during launch.");
            return true;
        }

        nint target = 0;
        EnumWindows((candidate, _) =>
        {
            if (GetWindowThreadProcessId(candidate, out uint pid) == 0 || pid != game.Id) return true;
            var name = new StringBuilder(32);
            GetClassNameW(candidate, name, name.Capacity);
            if (name.ToString() != "UnityWndClass") return true;
            target = candidate;
            return false;
        }, 0);
        if (target == 0) return false;
        if (IsWindowVisible(target)) throw new InvalidOperationException("Unity showed its window before startup protection could be applied.");

        window = target;
        owner = (uint)game.Id;
        originalEnabled = IsWindowEnabled(window);
        enabledStateCaptured = true;
        nint snapshot = NewEmptyRegion();
        if (GetWindowRgn(window, snapshot) != 0) originalRegion = snapshot;
        else DeleteObject(snapshot);

        nint empty = NewEmptyRegion();
        if (SetWindowRgn(window, empty, false) == 0)
        {
            DeleteObject(empty);
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not suppress the Unity window's startup drawing.");
        }
        regionApplied = true;
        EnableWindow(window, false);
        RequireProtected();
        if (IsWindowVisible(window))
            throw new InvalidOperationException("Unity showed its window before startup protection could be verified.");
        Console.WriteLine($"Protected hidden Unity window {window:x} at tick {Environment.TickCount64}.");
        return true;
    }

    internal void RequireProtected()
    {
        nint region = NewEmptyRegion();
        try
        {
            if (!StillOwnsWindow() || IsWindowEnabled(window) || GetWindowRgn(window, region) != EmptyRegion)
                throw new InvalidOperationException("Could not verify Unity startup window protection.");
        }
        finally { DeleteObject(region); }
    }

    public void Dispose()
    {
        if (window == 0) return;
        if (StillOwnsWindow())
        {
            Win32Exception? regionError = null;
            if (regionApplied)
            {
                if (SetWindowRgn(window, originalRegion, true) != 0)
                {
                    originalRegion = 0;
                    regionApplied = false;
                }
                else regionError = new Win32Exception(Marshal.GetLastWin32Error(), "Could not restore the Unity window's drawing region.");
            }
            if (enabledStateCaptured)
            {
                EnableWindow(window, originalEnabled);
                enabledStateCaptured = IsWindowEnabled(window) != originalEnabled;
            }
            if (enabledStateCaptured)
                throw new InvalidOperationException("Could not restore the Unity window's input state." + (regionError == null ? "" : " " + regionError.Message));
            if (regionError != null) throw regionError;
            Console.WriteLine($"Restored Unity window {window:x} at tick {Environment.TickCount64}.");
        }
        if (originalRegion != 0) DeleteObject(originalRegion);
        originalRegion = 0;
        window = 0;
    }

    private bool StillOwnsWindow() => window != 0 && GetWindowThreadProcessId(window, out uint pid) != 0 && pid == owner;

    private static nint NewEmptyRegion()
    {
        nint region = CreateRectRgn(0, 0, 0, 0);
        if (region == 0) throw new InvalidOperationException("Could not allocate a Win32 window region.");
        return region;
    }

    private delegate bool EnumerateWindow(nint window, nint data);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool EnumWindows(EnumerateWindow callback, nint data);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder name, int capacity);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool EnableWindow(nint window, bool enable);
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] private static extern int SetWindowRgn(nint window, nint region, bool redraw);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetWindowRgn(nint window, nint region);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteObject(nint region);
}
