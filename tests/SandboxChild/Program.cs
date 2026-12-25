using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;

// 一次做一件事，用結束代碼回報。讀到的內容不印也不回傳，只回報做不做得到。
const int Done = 0;
const int Mismatch = 1;
const int NotFound = 2;
const int Denied = 5;
const int OutOfMemory = 7003;
const int Other = 7999;

try
{
    return args[0] switch
    {
        "ok" => Done,
        "read" => Run(() => File.ReadAllBytes(args[1])),
        "write" => Write(args[1]),
        "cred" => ReadCredential(args[1]),
        "spawn" => Spawn(),
        "alloc" => Allocate(int.Parse(args[1])),
        "env" => Environment.GetEnvironmentVariable(args[1]) == args[2] ? Done : Mismatch,
        "sleep" => Run(() => Thread.Sleep(TimeSpan.FromSeconds(60))),
        "pipe" => Pipe(args[1]),
        "desktop" => DesktopName() == args[1] ? Done : Mismatch,
        "window" => Native.FindWindowW(null, args[1]) != 0 ? Done : NotFound,
        "user-desktop" => OpenUserDesktop(),
        _ => Other,
    };
}
catch (UnauthorizedAccessException)
{
    return Denied;
}
catch (Win32Exception e)
{
    return e.NativeErrorCode;
}
catch (OutOfMemoryException)
{
    return OutOfMemory;
}
catch (IOException e) when ((e.HResult & 0xFFFF0000) == 0x80070000)
{
    return e.HResult & 0xFFFF;
}
catch (Exception)
{
    return Other;
}

static int Run(Action action)
{
    action();
    return Done;
}

static int Write(string folder)
{
    var file = Path.Combine(folder, $"SandboxChild-{Guid.NewGuid():N}.txt");
    File.WriteAllText(file, "sandbox");
    File.Delete(file);
    return Done;
}

static int ReadCredential(string target)
{
    if (!Native.CredReadW(target, 1, 0, out var credential)) return Marshal.GetLastWin32Error();
    Native.CredFree(credential);
    return Done;
}

static int Spawn()
{
    var start = new ProcessStartInfo("cmd.exe", "/c exit 0") { UseShellExecute = false, CreateNoWindow = true };
    using var child = Process.Start(start) ?? throw new InvalidOperationException("Process.Start 回傳 null");
    child.WaitForExit();
    return Done;
}

static int Allocate(int megabytes)
{
    var kept = new List<byte[]>();
    for (var i = 0; i < megabytes / 10; i++)
    {
        var block = new byte[10 * 1024 * 1024];
        block.AsSpan().Fill(1);
        kept.Add(block);
    }
    GC.KeepAlive(kept);
    return Done;
}

static int Pipe(string name)
{
    using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut);
    client.Connect(TimeSpan.FromSeconds(5));
    client.WriteByte(1);
    client.Flush();
    return Done;
}

// 「工作站\桌面」，例如使用者看到的是 WinSta0\Default
static string DesktopName() =>
    $@"{Native.NameOf(Native.GetProcessWindowStation())}\{Native.NameOf(Native.GetThreadDesktop(Native.GetCurrentThreadId()))}";

// 惡意的程式會自己想辦法接回使用者的桌面。接得回去是 Done，不然是 Windows 給的錯誤碼
static int OpenUserDesktop()
{
    const uint maximumAllowed = 0x02000000;
    const uint readAttributes = 0x0002;
    foreach (var access in new[] { maximumAllowed, readAttributes })
    {
        var station = Native.OpenWindowStationW("WinSta0", false, access);
        if (station == 0) continue;
        if (Native.SetProcessWindowStation(station)) return Done;
    }

    var error = Marshal.GetLastWin32Error();
    return Native.OpenInputDesktop(0, false, maximumAllowed) != 0 ? Done : error;
}

internal static class Native
{
    private const int ObjectName = 2;

    public static string NameOf(nint handle)
    {
        var name = new char[256];
        if (!GetUserObjectInformationW(handle, ObjectName, name, name.Length * sizeof(char), out _)) throw new Win32Exception();
        return new string(name).TrimEnd('\0');
    }

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint GetProcessWindowStation();

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern bool SetProcessWindowStation(nint station);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint GetThreadDesktop(uint thread);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint OpenWindowStationW(string name, bool inherit, uint access);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint FindWindowW(string? className, string title);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetUserObjectInformationW(nint handle, int index, [Out] char[] info, int bytes, out int needed);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern bool CredReadW(string target, uint type, uint flags, out nint credential);

    [DllImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern void CredFree(nint credential);
}
