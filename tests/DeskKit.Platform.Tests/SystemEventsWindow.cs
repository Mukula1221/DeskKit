using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DeskKit.Platform.Tests;

/// <summary>找出 SystemEvents 在這個程序裡建立的隱藏視窗，對它送出電源訊息。</summary>
[SupportedOSPlatform("windows")]
internal static class SystemEventsWindow
{
    private const string ClassPrefix = ".NET-BroadcastEventWindow.";
    private const uint PowerBroadcast = 0x0218;
    private const nint ResumeSuspend = 7;
    private const uint AbortIfHung = 2;

    private delegate bool WindowFound(nint window, nint parameter);

    /// <summary>返回時 SystemEvents 的訂閱者都已經呼叫過了。</summary>
    public static void SendWakeUp()
    {
        var window = Find();
        Assert.True(window != 0, "這個程序裡沒有 SystemEvents 的視窗");
        Assert.True(
            SendMessageTimeoutW(window, PowerBroadcast, ResumeSuspend, 0, AbortIfHung, 5000, out _) != 0,
            "SystemEvents 的視窗沒有回應");
    }

    private static nint Find()
    {
        nint found = 0;
        EnumWindows(
            (window, _) =>
            {
                GetWindowThreadProcessId(window, out var process);
                if (process != Environment.ProcessId) return true;

                var name = new char[256];
                var length = GetClassNameW(window, name, name.Length);
                if (!new string(name, 0, length).StartsWith(ClassPrefix, StringComparison.Ordinal)) return true;

                found = window;
                return false;
            },
            0);
        return found;
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool EnumWindows(WindowFound found, nint parameter);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(nint window, out int process);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetClassNameW(nint window, [Out] char[] name, int size);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SendMessageTimeoutW(nint window, uint message, nint wParam, nint lParam, uint flags, uint milliseconds, out nint result);
}
