using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DeskKit.Platform.Sandbox;

/// <summary>
/// 用 macOS 內建的沙箱執行一支程式。裡面的程式只讀得到開放的資料夾和系統的函式庫，只寫得進 <see cref="Folder"/>。
/// 讀不到使用者的檔案和鑰匙圈，碰不到畫面、剪貼簿和別的程式，也不能再開別的程式。
/// </summary>
/// <remarks>
/// <para>一般使用者就能用，不用系統管理員權限。可以從多個執行緒呼叫，但是一個物件只給一支程式用。</para>
/// <para>
/// 裡面的程式連得到網路，包含公司內部的主機，因為 macOS 的沙箱分不出內網和外網。這台電腦自己開的 port 和別的程式的 socket 連不到。
/// 只能用 IPv4。.NET 的程式會自動改用 IPv4，不用另外設定。
/// </para>
/// <para>
/// 用的是系統的 <c>sandbox-exec</c>。Apple 把它標成不建議使用，但是目前每一版 macOS 都有。哪一天拿掉了，<see cref="Start"/> 會丟例外，
/// 不會改成不關沙箱就執行。
/// </para>
/// </remarks>
[SupportedOSPlatform("macos")]
public sealed class SeatbeltSandbox
{
    private const string Tool = "/usr/bin/sandbox-exec";

    // 最後一個符合的規則才算數，所以先放開再擋。路徑都用參數帶進來，資料夾名稱有什麼字都不會變成規則
    private const string Rules = """
        (version 1)
        (deny default)
        (import "system.sb")

        ; 只能變成指定的那一支程式，不能再開別的
        (allow process-exec (literal (param "PROGRAM")))
        (allow process-info* (target self))
        (allow signal (target self))
        (allow sysctl-read)

        ; 系統的函式庫和設定
        (allow file-read* (subpath "/System") (subpath "/usr/lib") (subpath "/usr/share") (subpath "/private/etc/ssl") (subpath "/private/var/db/timezone")
          (literal "/private/etc/hosts") (literal "/private/etc/resolv.conf") (literal "/private/etc/localtime")
          (literal "/dev/null") (literal "/dev/random") (literal "/dev/urandom"))
        (allow file-map-executable (subpath "/System") (subpath "/usr/lib"))

        ; 自己的資料夾
        (allow file-read* file-write* (subpath (param "FOLDER")))

        ; 查網址、讀 proxy 設定、驗憑證。SecurityServer 是驗憑證要用的，鑰匙圈的檔案沒有開放，所以讀不到密碼
        ; 只開放 IPv4：::ffff:127.0.0.1 這種寫法連得到本機，但是 localhost 的規則認不出來
        (allow network-outbound (remote ip4 "*:*") (literal "/private/var/run/mDNSResponder"))
        (deny network-outbound (remote ip4 "localhost:*"))
        (allow system-socket)
        (allow mach-lookup
          (global-name "com.apple.SystemConfiguration.configd") (global-name "com.apple.SystemConfiguration.DNSConfiguration")
          (global-name "com.apple.dnssd.service") (global-name "com.apple.system.opendirectoryd.libinfo") (global-name "com.apple.networkd")
          (global-name "com.apple.trustd") (global-name "com.apple.trustd.agent") (global-name "com.apple.SecurityServer"))

        """;

    // 這支程式的環境變數可能有密碼或 token，所以只帶這些過去。macOS 分大小寫，兩種寫法都有人用
    private static readonly string[] KeptEnvironment =
    [
        "LANG", "LC_ALL",
        // .NET 裝在別的地方時，靠這些找到 runtime
        "DOTNET_ROOT", "DOTNET_ROOT_ARM64", "DOTNET_ROOT_X64",
        "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY", "http_proxy", "https_proxy", "all_proxy", "no_proxy",
    ];

    private readonly string _tool;
    private readonly object _gate = new();
    private readonly List<string> _readable = [];
    private readonly List<string> _sockets = [];

    /// <summary>準備一個沙箱，還沒有執行任何程式。</summary>
    /// <param name="folder">給裡面的程式讀寫的資料夾，沒有的話會建立，只有目前的使用者進得去。不同的沙箱要用不同的資料夾，才不會互相讀到。</param>
    /// <exception cref="PlatformNotSupportedException">作業系統不是 macOS。</exception>
    /// <exception cref="ArgumentException"><paramref name="folder"/> 是 null 或空的。</exception>
    /// <exception cref="IOException">資料夾建立不了。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限建立資料夾。</exception>
    public SeatbeltSandbox(string folder)
        : this(folder, OperatingSystem.IsMacOS() ? Tool : throw new PlatformNotSupportedException("SeatbeltSandbox 只能在 macOS 使用。"))
    {
    }

    internal SeatbeltSandbox(string folder, string tool)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);

        const UnixFileMode onlyThisUser = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(Path.Combine(folder, "tmp"), onlyThisUser);
        File.SetUnixFileMode(folder, onlyThisUser);
        Folder = RealPath(folder);
        _tool = tool;
    }

    /// <summary>裡面的程式可以讀寫的資料夾，完整路徑。<c>HOME</c> 指到這裡，<c>TMPDIR</c> 是底下的 <c>tmp</c>。</summary>
    public string Folder { get; }

    /// <summary>讓裡面的程式讀得到一個資料夾，也能載入裡面的函式庫。程式自己所在的資料夾也要開放。</summary>
    /// <param name="folder">要開放的資料夾，包含底下的全部。</param>
    /// <exception cref="ArgumentException"><paramref name="folder"/> 是 null 或空的。</exception>
    /// <exception cref="DirectoryNotFoundException">沒有這個資料夾。</exception>
    /// <exception cref="IOException">查不到真正的路徑。</exception>
    public void AllowRead(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        var real = RealPath(folder);
        lock (_gate) _readable.Add(real);
    }

    /// <summary>建立一條通道，裡面的程式連得到，別的使用者和別的沙箱連不到。要在 <see cref="Start"/> 之前呼叫，而且用完要 <see cref="IDisposable.Dispose"/>。</summary>
    /// <param name="name">裡面的程式用 <c>NamedPipeClientStream(".", name)</c> 連的名稱。</param>
    /// <returns>這一邊的通道，還沒有人連上。</returns>
    /// <exception cref="IOException">通道建立不了。</exception>
    public NamedPipeServerStream CreatePipe(out string name)
    {
        // macOS 的 socket 路徑最多 103 個字，放在 Folder 可能太長。暫存資料夾只有自己進得去
        name = Path.Combine(RealPath(Path.GetTempPath()), $"DK.{Guid.NewGuid():N}");
        var pipe = new NamedPipeServerStream(
            name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.FirstPipeInstance | PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        lock (_gate) _sockets.Add(name);
        return pipe;
    }

    /// <summary>在沙箱裡執行一支程式。</summary>
    /// <remarks>
    /// 這支程式的環境變數不會帶過去，因為裡面可能有密碼或 token，只帶語言、proxy 和找得到 .NET 需要的。
    /// </remarks>
    /// <param name="program">程式的完整路徑，它的資料夾要先 <see cref="AllowRead"/>。</param>
    /// <param name="arguments">參數，一項一個，不用加引號。</param>
    /// <param name="environment">另外給的環境變數。</param>
    /// <param name="heapLimit">最多用多少記憶體，單位是 byte。只限制得了 .NET 程式的物件，用完時裡面的程式會收到 <see cref="OutOfMemoryException"/>。</param>
    /// <returns>執行中的程式，用完要 <see cref="IDisposable.Dispose"/>。裡面的規則有錯的話，會馬上結束，結束代碼是 65。</returns>
    /// <exception cref="ArgumentException"><paramref name="program"/> 不是完整路徑。</exception>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="heapLimit"/> 不是正數。</exception>
    /// <exception cref="IOException">找不到 <paramref name="program"/>。</exception>
    /// <exception cref="Win32Exception">這台 Mac 沒有 <c>sandbox-exec</c>，或開不起來。</exception>
    public Process Start(string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment, long heapLimit)
    {
        ArgumentException.ThrowIfNullOrEmpty(program);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heapLimit);
        if (!Path.IsPathFullyQualified(program)) throw new ArgumentException("要給完整路徑。", nameof(program));

        var real = RealPath(program);
        var start = new ProcessStartInfo(_tool) { UseShellExecute = false, WorkingDirectory = Folder };
        foreach (var argument in SandboxArguments(real)) start.ArgumentList.Add(argument);
        start.ArgumentList.Add(real);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        SetEnvironment(start.Environment, environment, heapLimit);
        return Process.Start(start) ?? throw new Win32Exception("macOS 沒有開啟程式。");
    }

    /// <summary>macOS 看的是沒有 symlink 的路徑，例如 <c>/var</c> 其實是 <c>/private/var</c>。</summary>
    internal static string RealPath(string path)
    {
        var found = realpath(path, 0);
        if (found == 0)
        {
            var error = new Win32Exception(Marshal.GetLastPInvokeError());
            throw Directory.Exists(path) || File.Exists(path) ? new IOException($"查不到真正的路徑：{path}", error) : new DirectoryNotFoundException($"找不到 {path}", error);
        }

        try
        {
            return Marshal.PtrToStringUTF8(found)!;
        }
        finally
        {
            free(found);
        }
    }

    private List<string> SandboxArguments(string program)
    {
        string[] readable, sockets;
        lock (_gate) (readable, sockets) = ([.. _readable.Distinct()], [.. _sockets]);

        List<string> parameters = ["-D", $"PROGRAM={program}", "-D", $"FOLDER={Folder}"];
        var rules = Rules + Lines("READ", readable, "(allow file-read* file-map-executable (subpath {0}))")
                          // 一層一層往下找檔案時，要看得到上面的資料夾存在。看不到裡面有什麼
                          + Lines("ABOVE", [.. readable.Append(Folder).SelectMany(Ancestors).Distinct()], "(allow file-read-metadata (literal {0}))")
                          + Lines("SOCKET", sockets, "(allow network-outbound (literal {0}))");
        return ["-p", rules, .. parameters];

        string Lines(string name, IReadOnlyList<string> paths, string rule)
        {
            var lines = "";
            for (var i = 0; i < paths.Count; i++)
            {
                var parameter = string.Create(CultureInfo.InvariantCulture, $"{name}{i}");
                parameters.AddRange(["-D", $"{parameter}={paths[i]}"]);
                lines += rule.Replace("{0}", $"(param \"{parameter}\")", StringComparison.Ordinal) + "\n";
            }

            return lines;
        }
    }

    private static IEnumerable<string> Ancestors(string path)
    {
        for (var above = Path.GetDirectoryName(path); above is not null; above = Path.GetDirectoryName(above)) yield return above;
    }

    private void SetEnvironment(IDictionary<string, string?> target, IReadOnlyDictionary<string, string> extra, long heapLimit)
    {
        var kept = KeptEnvironment.Where(target.ContainsKey).ToDictionary(name => name, name => target[name]);
        target.Clear();
        foreach (var (name, value) in kept) target[name] = value;

        // 時區是使用者的設定，沙箱裡讀不到，不帶過去的話時間會差好幾個小時
        target["TZ"] = TimeZoneInfo.Local.Id;
        target["DOTNET_GCHeapHardLimit"] = heapLimit.ToString("X", CultureInfo.InvariantCulture);

        // 沙箱只開放 IPv4，不說的話 .NET 會用 IPv6 的 socket 連 IPv4 的位址，連不出去
        target["DOTNET_SYSTEM_NET_DISABLEIPV6"] = "1";

        // .NET 的偵錯通道，別的程式連得進來
        target["DOTNET_EnableDiagnostics"] = "0";
        foreach (var (name, value) in extra) target[name] = value;

        // 放最後，不能換成別的地方，換了也寫不進去
        target["HOME"] = Folder;
        target["TMPDIR"] = Path.Combine(Folder, "tmp") + "/";
    }

    [DllImport("/usr/lib/libSystem.B.dylib", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern nint realpath(string path, nint resolved);

    [DllImport("/usr/lib/libSystem.B.dylib")]
    private static extern void free(nint memory);
}
