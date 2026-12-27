using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;

// 一次做一件事，用結束代碼回報。讀到的內容不印也不回傳，只回報做不做得到。
// macOS 的結束代碼只有 0 到 255，超過的只留最低的 8 個 bit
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
        "list" => Run(() => _ = Directory.GetFileSystemEntries(args[1])),
        "write" => Write(args[1]),
        "cred" => ReadCredential(args[1]),
        "spawn" => Spawn(args[1..]),
        "alloc" => Allocate(int.Parse(args[1])),
        "env" => Environment.GetEnvironmentVariable(args[1]) == args[2] ? Done : Mismatch,
        "sleep" => Run(() => Thread.Sleep(TimeSpan.FromSeconds(60))),
        "pipe" => Pipe(args[1]),
        "desktop" => DesktopName() == args[1] ? Done : Mismatch,
        "window" => Native.FindWindowW(null, args[1]) != 0 ? Done : NotFound,
        "user-desktop" => OpenUserDesktop(),
        "own" => string.Equals(Environment.GetEnvironmentVariable(args[1]), args[2], StringComparison.Ordinal) ? Write(args[2]) : Mismatch,
        "zone" => TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.UtcNow).ToString() == args[1] ? Done : Mismatch,
        "tcp" => Connect(SocketFor(args[1]), s => s.Connect(System.Net.IPAddress.Parse(args[2]), int.Parse(args[3]))),
        "socket" => Connect(new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified), s => s.Connect(new UnixDomainSocketEndPoint(args[1]))),
        "https" => Https(args[1]),
        "keychain" => MacNative.FindPassword(args[1], args[2]) == 0 ? Done : NotFound,
        "service" => MacNative.FindService(args[1]) == 0 ? Done : NotFound,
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

// 執行別的程式，沒有指定的話執行一個什麼都不做的
static int Spawn(string[] command)
{
    var start = command is [var program, .. var arguments] ? new ProcessStartInfo(program, arguments)
        : OperatingSystem.IsWindows() ? new ProcessStartInfo("cmd.exe", "/c exit 0")
        : new ProcessStartInfo("/usr/bin/true");
    start.UseShellExecute = false;
    start.CreateNoWindow = true;
    using var child = Process.Start(start) ?? throw new InvalidOperationException("Process.Start 回傳 null");
    child.WaitForExit();
    return child.ExitCode == 0 ? Done : Other;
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

// 惡意的程式不會照設定用 IPv4，所以自己指定要用哪一種 socket
static Socket SocketFor(string family)
{
    if (family == "4") return new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    return new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp) { DualMode = true };
}

static int Connect(Socket socket, Action<Socket> connect)
{
    using (socket)
    {
        try
        {
            connect(socket);
            return Done;
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.AccessDenied)
        {
            return Denied;
        }
    }
}

static int Https(string address)
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    using var answer = http.GetAsync(new Uri(address), HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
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

internal static class MacNative
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";

    /// <returns>macOS 的 OSStatus，0 是讀到了。</returns>
    public static int FindPassword(string service, string account) => SecKeychainFindGenericPassword(
        0, (uint)System.Text.Encoding.UTF8.GetByteCount(service), service, (uint)System.Text.Encoding.UTF8.GetByteCount(account), account, out _, out _, 0);

    /// <summary>連不連得到系統的服務，例如剪貼簿。</summary>
    public static int FindService(string name) =>
        bootstrap_look_up((uint)Marshal.ReadInt32(NativeLibrary.GetExport(NativeLibrary.Load(LibSystem), "bootstrap_port")), name, out _);

    [DllImport(Security, CharSet = CharSet.Ansi)]
    private static extern int SecKeychainFindGenericPassword(
        nint keychain, uint serviceLength, string service, uint accountLength, string account, out uint passwordLength, out nint password, nint item);

    [DllImport(LibSystem, CharSet = CharSet.Ansi)]
    private static extern int bootstrap_look_up(uint bootstrap, string name, out uint port);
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
