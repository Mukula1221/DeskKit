using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DeskKit.Platform.Sandbox;

namespace DeskKit.Platform.Tests;

/// <summary>macOS 的沙箱。會真的在沙箱裡執行 SandboxChild，每則測試用自己的資料夾，做完刪掉。</summary>
[SupportedOSPlatform("macos")]
public sealed class SeatbeltSandboxTests : IDisposable
{
    private const int Done = 0;
    private const int NotFound = 2;
    private const int Denied = 5;

    // SandboxChild 的 7003，macOS 只留最低的 8 個 bit
    private const int OutOfMemory = 7003 & 0xFF;
    private const long HeapLimit = 512L * 1024 * 1024;

    private readonly DirectoryInfo _root;
    private readonly string _child = Path.Combine(AppContext.BaseDirectory, "SandboxChild");
    private readonly SeatbeltSandbox _sandbox;

    public SeatbeltSandboxTests()
    {
        // 略過的測試不會呼叫 Dispose，所以確定要跑才建立資料夾
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "這個沙箱只有 macOS 有");
        _root = Directory.CreateTempSubdirectory("dk-seatbelt-");
        _sandbox = NewSandbox("own");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public async Task ProgramFolderNotAllowed_CannotRun()
    {
        Assert.NotEqual(Done, await RunAsync(new SeatbeltSandbox(Path.Combine(_root.FullName, "closed")), "ok"));
    }

    [Fact]
    public async Task AfterAllowRead_Runs() => Assert.Equal(Done, await RunAsync("ok"));

    [Fact]
    public async Task Child_CannotReadListOrWriteUserFiles()
    {
        var closed = _root.CreateSubdirectory("closed").FullName;
        var file = Path.Combine(closed, "secret.txt");
        File.WriteAllText(file, "不該被讀到");

        Assert.Equal(Denied, await RunAsync("read", file));
        Assert.Equal(Denied, await RunAsync("list", closed));
        Assert.Equal(Denied, await RunAsync("write", closed));
        Assert.Equal(Denied, await RunAsync("list", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));

        // 開放的資料夾只能讀
        Assert.Equal(Done, await RunAsync("list", AppContext.BaseDirectory));
        Assert.Equal(Denied, await RunAsync("write", AppContext.BaseDirectory));
    }

    [Fact]
    public async Task Child_CanWriteOwnFolder_ButNotTheFolderOfAnotherSandbox()
    {
        var other = NewSandbox("other");

        Assert.Equal(Done, await RunAsync("write", _sandbox.Folder));
        Assert.Equal(Denied, await RunAsync("write", other.Folder));
        Assert.Equal(Denied, await RunAsync("list", other.Folder));
    }

    [Fact]
    public async Task HomeAndTemp_AreOwnFolder_EvenWhenOverridden()
    {
        var elsewhere = new Dictionary<string, string> { ["HOME"] = _root.FullName, ["TMPDIR"] = _root.FullName };

        Assert.Equal(Done, await RunAsync(_sandbox, elsewhere, "own", "HOME", _sandbox.Folder));
        Assert.Equal(Done, await RunAsync(_sandbox, elsewhere, "own", "TMPDIR", Path.Combine(_sandbox.Folder, "tmp") + "/"));
    }

    [Fact]
    public void Folder_IsForThisUserOnly() =>
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_sandbox.Folder));

    [Fact]
    public async Task Environment_OnlyWhatWasGiven()
    {
        var secret = $"DESKKIT_TEST_{Guid.NewGuid():N}";
        Environment.SetEnvironmentVariable(secret, "token");
        Environment.SetEnvironmentVariable("https_proxy", "http://proxy.example.com:8080");
        try
        {
            Assert.NotEqual(Done, await RunAsync("env", secret, "token"));
            Assert.Equal(Done, await RunAsync("env", "https_proxy", "http://proxy.example.com:8080"));
            Assert.Equal(Done, await RunAsync(_sandbox, new Dictionary<string, string> { ["GIVEN"] = "有 空白\"" }, "env", "GIVEN", "有 空白\""));
        }
        finally
        {
            Environment.SetEnvironmentVariable(secret, null);
            Environment.SetEnvironmentVariable("https_proxy", null);
        }
    }

    // 通知的時間用使用者的時區顯示，讀不到的話會差好幾個小時
    [Fact]
    public async Task TimeZone_IsTheSame() =>
        Assert.Equal(Done, await RunAsync("zone", TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.UtcNow).ToString()));

    [Fact]
    public async Task Child_CannotStartAnotherProgram() => Assert.NotEqual(Done, await RunAsync("spawn"));

    [Fact]
    public async Task Child_CannotReadTheKeychain()
    {
        var app = $"DeskKitSandboxTest-{Guid.NewGuid():N}";
        var store = new MacSecretStore(app);
        store.Write("pw", "不該被讀到");
        try
        {
            Assert.Equal(NotFound, await RunAsync("keychain", app, "pw"));

            // 密碼是 security 存的，任何程式叫它來讀都讀得到，所以沙箱裡不能執行它
            Assert.NotEqual(Done, await RunAsync("spawn", "/usr/bin/security", "find-generic-password", "-s", app, "-a", "pw", "-w"));
        }
        finally
        {
            store.Delete("pw");
        }
    }

    // 剪貼簿、畫面、打開別的程式、操作別的程式，都要透過這些系統服務
    [Theory]
    [InlineData("com.apple.pasteboard.1")]
    [InlineData("com.apple.windowserver.active")]
    [InlineData("com.apple.coreservices.launchservicesd")]
    [InlineData("com.apple.coreservices.appleevents")]
    [InlineData("com.apple.securityd.xpc")]
    [InlineData("com.apple.tccd")]
    public async Task Child_CannotReachSystemServices(string service)
    {
        Assert.Equal(NotFound, await RunAsync("service", service));
    }

    // 找得到開放的服務，才代表上面的測試不是因為別的原因找不到
    [Fact]
    public async Task Child_ReachesTheServicesItNeeds() => Assert.Equal(Done, await RunAsync("service", "com.apple.trustd.agent"));

    // 這台電腦上的其他程式常開 port 給自己用，不會檢查是誰連的。每一種寫法都要擋
    [Theory]
    [InlineData("4", "127.0.0.1")]
    [InlineData("6", "::1")]
    [InlineData("6", "::ffff:127.0.0.1")]
    [InlineData("4", "0.0.0.0")]
    [InlineData("4", "這台電腦在區域網路的位址")]
    public async Task Child_CannotConnectToThisMac(string family, string address)
    {
        if (!IPAddress.TryParse(address, out _)) address = LanAddress();
        using var listener = TcpListener.Create(0);
        listener.Start();

        var result = await RunAsync("tcp", family, address, $"{((IPEndPoint)listener.LocalEndpoint).Port}");

        Assert.False(listener.Pending(), $"用 {address} 連到了");
        Assert.Equal(Denied, result);
    }

    [Fact]
    public async Task Child_CannotConnectToSocketsOfOtherPrograms()
    {
        var path = Path.Combine(SeatbeltSandbox.RealPath(Path.GetTempPath()), $"dk{Guid.NewGuid():N}"[..20]);
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen();
        try
        {
            Assert.Equal(Denied, await RunAsync("socket", path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // 會連外網，只在 CI 跑
    [Fact]
    public async Task Child_CanUseHttps()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("CI") == "true", "要連外網，只在 CI 跑");

        Assert.Equal(Done, await RunAsync("https", "https://github.com"));
    }

    [Fact]
    public async Task Pipe_OnlyOwnSandboxCanConnect()
    {
        using var pipe = _sandbox.CreatePipe(out var name);
        Assert.NotEqual(Done, await RunAsync(NewSandbox("other"), "pipe", name));

        var connected = pipe.WaitForConnectionAsync(Ct);
        Assert.Equal(Done, await RunAsync("pipe", name));
        await connected.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal(1, pipe.ReadByte());
    }

    [Fact]
    public async Task Pipe_NameFitsInASocketPath()
    {
        using var pipe = _sandbox.CreatePipe(out var name);

        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(name), 1, 103);
        await Task.CompletedTask;
    }

    // 名稱裡有規則的語法也只是名稱
    [Theory]
    [InlineData("有 空白 和中文")]
    [InlineData("quote\" (allow default) (literal \"x")]
    [InlineData("back\\slash")]
    [InlineData("param) (allow default)")]
    public async Task StrangeFolderNames_AreOnlyNames(string name)
    {
        var closed = _root.CreateSubdirectory("closed").FullName;
        File.WriteAllText(Path.Combine(closed, "secret.txt"), "不該被讀到");
        var sandbox = NewSandbox(name);
        var shared = _root.CreateSubdirectory(name + "2");
        sandbox.AllowRead(shared.FullName);

        Assert.Equal(Done, await RunAsync(sandbox, "write", sandbox.Folder));
        Assert.Equal(Done, await RunAsync(sandbox, "list", shared.FullName));
        Assert.Equal(Denied, await RunAsync(sandbox, "read", Path.Combine(closed, "secret.txt")));
    }

    [Fact]
    public async Task Arguments_ReachChildUnchanged() =>
        Assert.Equal(Done, await RunAsync(_sandbox, new Dictionary<string, string> { ["A"] = "a \"b\" \\ 'c' $HOME" }, "env", "A", "a \"b\" \\ 'c' $HOME"));

    [Fact]
    public async Task OverTheLimit_RunsOutOfMemory()
    {
        using var child = _sandbox.Start(_child, ["alloc", "400"], new Dictionary<string, string>(), 100L * 1024 * 1024);
        await child.WaitForExitAsync(Ct).WaitAsync(TimeSpan.FromSeconds(60), Ct);

        Assert.Equal(OutOfMemory, child.ExitCode);
    }

    [Fact]
    public async Task Kill_EndsChild()
    {
        using var child = _sandbox.Start(_child, ["sleep"], new Dictionary<string, string>(), HeapLimit);

        child.Kill();
        await child.WaitForExitAsync(Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.NotEqual(Done, child.ExitCode);
    }

    // 不能變成沒有沙箱照樣執行
    [Fact]
    public void WithoutTheSystemTool_NothingRuns()
    {
        var sandbox = new SeatbeltSandbox(Path.Combine(_root.FullName, "no-tool"), "/usr/bin/no-such-sandbox-exec");
        sandbox.AllowRead(AppContext.BaseDirectory);

        Assert.Throws<Win32Exception>(() => sandbox.Start(_child, ["ok"], new Dictionary<string, string>(), HeapLimit));
    }

    [Fact]
    public void WrongArguments_Throw()
    {
        var none = new Dictionary<string, string>();

        Assert.Throws<ArgumentException>("folder", () => new SeatbeltSandbox(""));
        Assert.Throws<ArgumentException>("folder", () => _sandbox.AllowRead(""));
        Assert.Throws<DirectoryNotFoundException>(() => _sandbox.AllowRead(Path.Combine(_root.FullName, "missing")));
        Assert.Throws<ArgumentException>("program", () => _sandbox.Start("SandboxChild", [], none, HeapLimit));
        Assert.Throws<ArgumentNullException>("arguments", () => _sandbox.Start(_child, null!, none, HeapLimit));
        Assert.Throws<ArgumentNullException>("environment", () => _sandbox.Start(_child, [], null!, HeapLimit));
        Assert.Throws<ArgumentOutOfRangeException>("heapLimit", () => _sandbox.Start(_child, [], none, 0));
        Assert.Throws<DirectoryNotFoundException>(() => _sandbox.Start(Path.Combine(_root.FullName, "missing"), [], none, HeapLimit));
    }

    // SandboxChild 用電腦上的 .NET 執行，不是自己帶著，所以 .NET 的資料夾也要開放
    private SeatbeltSandbox NewSandbox(string name)
    {
        var sandbox = new SeatbeltSandbox(Path.Combine(_root.FullName, name));
        sandbox.AllowRead(AppContext.BaseDirectory);
        sandbox.AllowRead(DotnetRoot);
        return sandbox;
    }

    private static string DotnetRoot => Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));

    private static string LanAddress()
    {
        // 不會真的送出東西，只是問系統會用哪個位址
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Connect(IPAddress.Parse("192.0.2.1"), 9);
        return ((IPEndPoint)socket.LocalEndPoint!).Address.ToString();
    }

    private Task<int> RunAsync(params string[] arguments) => RunAsync(_sandbox, arguments);

    private Task<int> RunAsync(SeatbeltSandbox sandbox, params string[] arguments) => RunAsync(sandbox, new Dictionary<string, string>(), arguments);

    private async Task<int> RunAsync(SeatbeltSandbox sandbox, Dictionary<string, string> environment, params string[] arguments)
    {
        environment.TryAdd("DOTNET_ROOT", DotnetRoot);
        using var child = sandbox.Start(_child, arguments, environment, HeapLimit);
        await child.WaitForExitAsync(Ct).WaitAsync(TimeSpan.FromSeconds(60), Ct);
        return child.ExitCode;
    }
}
