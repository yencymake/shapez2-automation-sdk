using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Shapez2AutomationRunner;

internal sealed class BackgroundGameLaunch : IDisposable
{
    private static readonly nint BottomOfZOrder = 1;
    private const uint PreviousWindowInZOrder = 3;
    private const uint KeepPositionAndSize = 0x0001 | 0x0002;
    private const uint DoNotActivate = 0x0010;
    private const uint DoNotReorderOwner = 0x0200;
    private const uint PostToWindowThread = 0x4000;
    private static readonly TimeSpan WindowRequestTimeout = TimeSpan.FromSeconds(2);
    internal const int WindowPollMilliseconds = 100;
    private nint previousForeground;
    private uint previousForegroundOwner;
    private readonly BackgroundWindowRegion startupRegion = new();
    private readonly Action<string, string>? reportWarning;
    private readonly HashSet<string> reportedWarnings = new(StringComparer.Ordinal);
    private readonly bool isolatedDesktop;
    private readonly string isolatedDesktopName = "";
    private nint gameWindow;
    private bool windowReleased;
    private bool placementUnavailable;

    internal BackgroundGameLaunch(Action<string, string>? reportWarning)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Background launch requires Windows.");
        this.reportWarning = reportWarning;
        isolatedDesktop = IsIsolatedDesktop(out isolatedDesktopName);
        if (isolatedDesktop)
        {
            windowReleased = true;
            return;
        }
        try
        {
            previousForeground = GetForegroundWindow();
            GetWindowThreadProcessId(previousForeground, out previousForegroundOwner);
        }
        catch (Exception error) when (IsWindowFailure(error))
        {
            Warn("background-window-position-unconfirmed", error.Message);
            placementUnavailable = true;
        }
    }

    internal static bool IsIsolatedDesktop(out string desktopName)
    {
        desktopName = "";
        if (!OperatingSystem.IsWindows()) return false;
        nint desktop = GetThreadDesktop(GetCurrentThreadId());
        if (desktop == 0) return false;
        var buffer = new StringBuilder(256);
        if (!GetUserObjectInformationW(desktop, 2, buffer, buffer.Capacity * 2, out _))
            return false;
        desktopName = buffer.ToString();
        return !string.IsNullOrWhiteSpace(desktopName) &&
            !string.Equals(desktopName, "Default", StringComparison.OrdinalIgnoreCase);
    }

    internal static Process? Start(string graphicsArgument, IReadOnlyList<string> gameArgs, Func<string> findGameExecutable)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Background launch requires Windows.");

        if (IsIsolatedDesktop(out string desktopName))
        {
            string exePath = findGameExecutable();
            Console.WriteLine($"Starting {exePath} directly inside isolated desktop '{desktopName}' (SteamAppId=2162800, no handle inheritance)...");
            return StartWithoutHandleInheritance(exePath, graphicsArgument, gameArgs);
        }

        string? steamExe = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamExe", null) as string;
        if (string.IsNullOrWhiteSpace(steamExe) || !Path.IsPathFullyQualified(steamExe) || !File.Exists(steamExe))
            throw new InvalidOperationException("Background launch requires the Steam client registered for the current Windows user.");

        var start = new ProcessStartInfo(steamExe) { UseShellExecute = false };
        start.ArgumentList.Add("-silent");
        start.ArgumentList.Add("-applaunch");
        start.ArgumentList.Add("2162800");
        if (!string.IsNullOrEmpty(graphicsArgument)) start.ArgumentList.Add(graphicsArgument);
        foreach (string gameArg in gameArgs) start.ArgumentList.Add(gameArg);

        Console.WriteLine("Starting via the Steam client in background mode...");
        using Process request = Process.Start(start) ?? throw new InvalidOperationException("Steam launch request did not start.");
        return null;
    }

    internal bool KeepBehindForeground(Process? game)
    {
        if (game == null || game.HasExited || placementUnavailable) return false;
        if (isolatedDesktop) return HasUnityWindowInCurrentDesktop(game);
        if (!windowReleased && !TryProtectWindow(game)) return false;
        try { return PositionBehindForeground(game); }
        catch (Exception error) when (IsWindowFailure(error))
        {
            Warn("background-window-position-unconfirmed", error.Message);
            placementUnavailable = true;
            return false;
        }
    }

    private bool TryProtectWindow(Process game)
    {
        try
        {
            if (!startupRegion.TryProtect(game)) return false;
            gameWindow = startupRegion.Window;
        }
        catch (Exception error) when (IsWindowFailure(error))
        {
            Warn("background-window-protection-unavailable", error.Message);
            windowReleased = true;
            gameWindow = 0;
            Dispose();
        }
        return true;
    }

    private bool PositionBehindForeground(Process game)
    {
        nint foreground = GetForegroundWindow();
        if (foreground == 0 || GetWindowThreadProcessId(foreground, out uint foregroundOwner) == 0)
            return false;

        bool gameHasFocus = foregroundOwner == game.Id;
        if (!gameHasFocus)
        {
            previousForeground = foreground;
            previousForegroundOwner = foregroundOwner;
        }

        game.Refresh();
        if (game.HasExited) return false;

        nint window = game.MainWindowHandle;
        if (window == 0 || (gameWindow != 0 && window != gameWindow) || GetWindowThreadProcessId(window, out uint owner) == 0 || owner != game.Id)
            return false;
        if (!IsWindowVisible(window) || IsIconic(window)) return false;
        if (!gameHasFocus && IsBehind(window, foreground) && GetForegroundWindow() == foreground)
            return true;

        // Only restore focus when this game's startup took it from the observed foreground.
        if (gameHasFocus && previousForeground != 0 &&
            GetWindowThreadProcessId(previousForeground, out uint previousOwner) != 0 &&
            previousOwner == previousForegroundOwner && IsWindowVisible(previousForeground) &&
            !IsIconic(previousForeground) && GetForegroundWindow() == foreground)
            SetForegroundWindow(previousForeground);

        // Verify the posted request through the next observed Z-order and focus state.
        SetWindowPos(window, BottomOfZOrder, 0, 0, 0, 0,
            KeepPositionAndSize | DoNotActivate | DoNotReorderOwner | PostToWindowThread);
        return false;
    }

    internal void FinishStartup(Process? game)
    {
        if (isolatedDesktop)
        {
            if (WaitForBehindForeground(game))
                Console.WriteLine($"Verified Shapez 2 Unity window stays inside isolated desktop '{isolatedDesktopName}'.");
            else
                Warn("background-window-position-unconfirmed", $"Could not confirm that the Shapez 2 window stayed inside isolated desktop '{isolatedDesktopName}'.");
            return;
        }
        bool behind = WaitForBehindForeground(game);
        if (!windowReleased)
        {
            try { startupRegion.RequireProtected(); }
            catch (Exception error) when (IsWindowFailure(error))
            {
                Warn("background-window-protection-unavailable", error.Message);
            }
            Dispose();
            windowReleased = true;
            behind = WaitForBehindForeground(game);
        }
        if (!behind)
            Warn("background-window-position-unconfirmed", "Could not confirm that the visible Shapez 2 window was behind the foreground window at readiness.");
    }

    private bool WaitForBehindForeground(Process? game)
    {
        var timer = Stopwatch.StartNew();
        while (!KeepBehindForeground(game))
        {
            if (placementUnavailable || timer.Elapsed >= WindowRequestTimeout) return false;
            Thread.Sleep(WindowPollMilliseconds);
        }
        return true;
    }

    public void Dispose()
    {
        try { startupRegion.Dispose(); }
        catch (Exception error) when (IsWindowFailure(error))
        {
            Warn("background-window-restore-failed", error.Message);
        }
    }

    private void Warn(string code, string message)
    {
        if (!reportedWarnings.Add(code)) return;
        Console.Error.WriteLine($"Warning [{code}]: {message}");
        reportWarning?.Invoke(code, message);
    }

    private static bool IsWindowFailure(Exception error) =>
        error is Win32Exception or InvalidOperationException or DllNotFoundException or EntryPointNotFoundException;

    private static bool IsBehind(nint window, nint foreground)
    {
        var seen = new HashSet<nint>();
        for (nint current = GetWindow(window, PreviousWindowInZOrder); current != 0 && seen.Add(current);
            current = GetWindow(current, PreviousWindowInZOrder))
        {
            if (current == foreground) return true;
        }
        return false;
    }

    private static bool HasUnityWindowInCurrentDesktop(Process game)
    {
        if (game.HasExited) return false;
        bool found = false;
        EnumWindows((candidate, _) =>
        {
            if (GetWindowThreadProcessId(candidate, out uint pid) == 0 || pid != (uint)game.Id) return true;
            var name = new StringBuilder(32);
            GetClassNameW(candidate, name, name.Capacity);
            if (name.ToString() != "UnityWndClass") return true;
            found = true;
            return false;
        }, 0);
        return found;
    }

    private static Process StartWithoutHandleInheritance(string exePath, string graphicsArgument, IReadOnlyList<string> gameArgs)
    {
        var env = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string k && entry.Value is string v) env[k] = v;
        }
        env["SteamAppId"] = "2162800";
        env["SteamGameId"] = "2162800";

        var envBlock = new StringBuilder(4096);
        foreach (var kv in env)
            envBlock.Append(kv.Key).Append('=').Append(kv.Value).Append('\0');
        envBlock.Append('\0');

        string cmdLine = string.Join(" ", new[] { $"\"{exePath}\"" }
            .Concat(string.IsNullOrEmpty(graphicsArgument) ? Array.Empty<string>() : new[] { graphicsArgument })
            .Concat(gameArgs.Select(Shapez2Automation.GameLaunchArguments.QuoteForWindowsCommandLine)));
        var cmdBuf = new StringBuilder(cmdLine);
        string workDir = Path.GetDirectoryName(exePath) ?? "";

        var si = new STARTUPINFOW { cb = Marshal.SizeOf<STARTUPINFOW>() };
        nint envPtr = Marshal.StringToHGlobalUni(envBlock.ToString());
        try
        {
            const uint CreateUnicodeEnvironment = 0x00000400;
            if (!CreateProcessW(
                exePath,
                cmdBuf,
                0,
                0,
                bInheritHandles: false,
                CreateUnicodeEnvironment,
                envPtr,
                workDir,
                ref si,
                out var pi))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Isolated-desktop CreateProcessW failed.");
            }
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            return Process.GetProcessById((int)pi.dwProcessId);
        }
        finally
        {
            Marshal.FreeHGlobal(envPtr);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFOW
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public nint lpReserved2;
        public nint hStdInput;
        public nint hStdOutput;
        public nint hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public nint hProcess;
        public nint hThread;
        public uint dwProcessId;
        public uint dwThreadId;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(
        string? lpApplicationName,
        StringBuilder lpCommandLine,
        nint lpProcessAttributes,
        nint lpThreadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
        uint dwCreationFlags,
        nint lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFOW lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint hObject);

    private delegate bool EnumerateWindow(nint window, nint data);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetThreadDesktop(uint threadId);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetUserObjectInformationW(nint obj, int index, StringBuilder info, int length, out int lengthNeeded);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumerateWindow callback, nint data);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint window, StringBuilder name, int capacity);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
