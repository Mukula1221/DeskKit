using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;

// 一次做一件事，用結束代碼回報。讀到的內容不印也不回傳，只回報做不做得到。
const int Done = 0;
const int Mismatch = 1;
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

internal static class Native
{
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern bool CredReadW(string target, uint type, uint flags, out nint credential);

    [DllImport("advapi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern void CredFree(nint credential);
}
