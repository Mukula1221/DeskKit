using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DeskKit.Platform.Tests;

/// <summary>測試程式自己所在的桌面，也就是使用者的桌面。</summary>
[SupportedOSPlatform("windows")]
internal static class UserDesktop
{
    private const int ObjectName = 2;

    /// <summary>「視窗工作站\桌面」，例如 <c>WinSta0\Default</c>。</summary>
    public static string Name() => $@"{NameOf(GetProcessWindowStation())}\{NameOf(GetThreadDesktop(GetCurrentThreadId()))}";

    private static string NameOf(nint handle)
    {
        var name = new char[256];
        if (!GetUserObjectInformationW(handle, ObjectName, name, name.Length * sizeof(char), out _)) throw new Win32Exception();
        return new string(name).TrimEnd('\0');
    }

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetProcessWindowStation();

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetThreadDesktop(uint thread);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetUserObjectInformationW(nint handle, int index, [Out] char[] info, int bytes, out int needed);

    /// <summary>一個看不見的視窗，標題讓別的程式找得到。</summary>
    internal sealed class Window : IDisposable
    {
        private readonly nint _handle;

        public Window(string title)
        {
            _handle = CreateWindowExW(0, "Static", title, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            if (_handle == 0) throw new Win32Exception();
            if (FindWindowW(null, title) == 0) throw new InvalidOperationException("自己也找不到剛建立的視窗，這個測試的找法壞了。");
        }

        public void Dispose() => DestroyWindow(_handle);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern nint CreateWindowExW(
            uint extendedStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern nint FindWindowW(string? className, string title);

        [DllImport("user32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool DestroyWindow(nint window);
    }
}
