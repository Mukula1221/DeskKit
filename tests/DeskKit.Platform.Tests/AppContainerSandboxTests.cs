using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using DeskKit.Platform.Sandbox;

namespace DeskKit.Platform.Tests;

// 會真的建 AppContainer、改暫存資料夾的權限：每則測試用自己的名稱和資料夾，Dispose 時刪掉
[SupportedOSPlatform("windows")]
public sealed class AppContainerSandboxTests : IDisposable
{
    private const int Mismatch = 1;
    private const int NotFound = 2;
    private const int AccessDenied = 5;
    private const int NotEnoughQuota = 1816;
    private const int OutOfMemory = 7003;

    private readonly SandboxFixture _box = SandboxFixture.Create();

    public void Dispose() => _box.Dispose();

    [Fact]
    public void CreateOrOpen_Twice_GivesSameSid()
    {
        var again = AppContainerSandbox.CreateOrOpen(_box.Sandbox.Name, "DeskKit 沙箱測試", []);

        Assert.Equal(_box.Sandbox.Sid, again.Sid);
        Assert.Equal(_box.Sandbox.Folder, again.Folder);
    }

    [Fact]
    public void Delete_Missing_DoesNothing()
    {
        AppContainerSandbox.Delete(SandboxFixture.NewName());
    }

    [Fact]
    public async Task Start_FolderNotAllowed_ChildCannotRun()
    {
        Assert.NotEqual(0, await _box.RunAsync("ok"));
    }

    [Fact]
    public async Task Start_AfterAllowRead_ChildRuns()
    {
        _box.Sandbox.AllowRead(_box.Folder);

        Assert.Equal(0, await _box.RunAsync("ok"));
    }

    [Fact]
    public void AllowRead_Twice_AddsOneRule()
    {
        Assert.True(_box.Sandbox.AllowRead(_box.Folder));
        Assert.False(_box.Sandbox.AllowRead(_box.Folder));

        var rules = new DirectoryInfo(_box.Folder).GetAccessControl()
            .GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Where(rule => rule.IdentityReference.Equals(_box.Sandbox.Sid));
        Assert.Single(rules);
    }

    // 程式同時開好幾個插件、各自一個 AppContainer 時，每個都要讀得到同一個程式資料夾（2026-12-09 驗收時發生）
    [Fact]
    public async Task AllowRead_SameFolderFromSeveralSandboxesAtOnce_EveryFileGetsEverySandbox()
    {
        var folder = _box.NewFolder();
        for (var i = 0; i < 200; i++) File.WriteAllBytes(Path.Combine(folder, $"file-{i}.dll"), []);
        var others = Enumerable.Range(0, 3)
            .Select(_ => AppContainerSandbox.CreateOrOpen(SandboxFixture.NewName(), "DeskKit 沙箱測試", []))
            .ToList();
        try
        {
            List<AppContainerSandbox> sandboxes = [_box.Sandbox, .. others];
            using var start = new Barrier(sandboxes.Count);
            await Task.WhenAll(sandboxes.Select(sandbox => Task.Run(() =>
            {
                start.SignalAndWait(TestContext.Current.CancellationToken);
                sandbox.AllowRead(folder);
            }, TestContext.Current.CancellationToken)));

            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var allowed = new FileInfo(file).GetAccessControl()
                    .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                    .Cast<FileSystemAccessRule>()
                    .Select(rule => rule.IdentityReference)
                    .ToHashSet();
                foreach (var sandbox in sandboxes) Assert.Contains(sandbox.Sid, allowed);
            }
        }
        finally
        {
            foreach (var other in others) AppContainerSandbox.Delete(other.Name);
        }
    }

    [Fact]
    public async Task Child_CannotReadCredential()
    {
        using var turn = new CredentialManagerTurn();
        var app = $"DeskKitSandboxTest-{Guid.NewGuid():N}";
        var store = new WindowsSecretStore(app);
        store.Write("pw", "不該被讀到");
        try
        {
            _box.Sandbox.AllowRead(_box.Folder);

            Assert.Equal(AccessDenied, await _box.RunAsync("cred", $"{app}/pw"));
        }
        finally
        {
            store.Delete("pw");
        }
    }

    [Fact]
    public async Task Child_CannotReadOrWriteUserFiles()
    {
        var closed = _box.NewFolder();
        var file = Path.Combine(closed, "secret.txt");
        File.WriteAllText(file, "不該被讀到");
        _box.Sandbox.AllowRead(_box.Folder);

        Assert.Equal(AccessDenied, await _box.RunAsync("read", file));
        Assert.Equal(AccessDenied, await _box.RunAsync("write", closed));
    }

    [Fact]
    public async Task Child_CanWriteOwnFolder()
    {
        _box.Sandbox.AllowRead(_box.Folder);

        Assert.Equal(0, await _box.RunAsync("write", _box.Sandbox.Folder));
    }

    [Fact]
    public async Task Environment_ReachesChild()
    {
        _box.Sandbox.AllowRead(_box.Folder);
        var environment = new Dictionary<string, string> { ["DESKKIT_SANDBOX_TEST"] = "hello" };

        Assert.Equal(0, await _box.RunAsync(new SandboxLimits(512UL * 1024 * 1024), environment, "env", "DESKKIT_SANDBOX_TEST", "hello"));
    }

    // 使用者的環境變數常常放 API key 或 token，沙箱裡的程式不能拿到
    [Fact]
    public async Task Environment_OfThisProgram_DoesNotReachChild()
    {
        _box.Sandbox.AllowRead(_box.Folder);
        using var variable = new TemporaryVariable($"DESKKIT_TEST_{Guid.NewGuid():N}", "不該被讀到");

        Assert.Equal(Mismatch, await _box.RunAsync("env", variable.Name, variable.Value));
    }

    // 公司的網路可能要設 proxy 才連得出去
    [Theory]
    [InlineData("HTTP_PROXY")]
    [InlineData("HTTPS_PROXY")]
    [InlineData("ALL_PROXY")]
    [InlineData("NO_PROXY")]
    public async Task Environment_ProxySettingsOfThisProgram_ReachChild(string name)
    {
        _box.Sandbox.AllowRead(_box.Folder);
        using var variable = new TemporaryVariable(name, "proxy.example.test");

        Assert.Equal(0, await _box.RunAsync("env", variable.Name, variable.Value));
    }

    // Windows 自己把 AppContainer 程式的 TEMP、TMP 換成它資料夾底下的 Temp，傳進去的值不算數
    [Fact]
    public async Task Temp_IsInsideOwnFolder_EvenWhenOverridden()
    {
        _box.Sandbox.AllowRead(_box.Folder);
        var environment = new Dictionary<string, string> { ["TEMP"] = _box.Folder, ["TMP"] = _box.Folder };
        var limits = new SandboxLimits(512UL * 1024 * 1024);
        var temp = Path.Combine(_box.Sandbox.Folder, "Temp");

        Assert.Equal(0, await _box.RunAsync(limits, environment, "env", "TEMP", temp));
        Assert.Equal(0, await _box.RunAsync(limits, environment, "env", "TMP", temp));
        Assert.Equal(0, await _box.RunAsync("write", temp));
    }

    [Fact]
    public async Task Arguments_WithSpacesAndQuotes_ReachChild()
    {
        _box.Sandbox.AllowRead(_box.Folder);
        const string value = @"a b ""c"" \""d\ e\";
        var environment = new Dictionary<string, string> { ["DESKKIT_SANDBOX_TEST"] = value };

        Assert.Equal(0, await _box.RunAsync(new SandboxLimits(512UL * 1024 * 1024), environment, "env", "DESKKIT_SANDBOX_TEST", value));
    }

    [Fact]
    public async Task Child_CannotStartAnotherProcess()
    {
        _box.Sandbox.AllowRead(_box.Folder);

        Assert.Equal(NotEnoughQuota, await _box.RunAsync("spawn"));
    }

    // 在同一個桌面的話，沙箱裡的程式截得到整個畫面、讀得到剪貼簿、監聽得到鍵盤，再從網路送出去
    [Fact]
    public async Task Child_IsNotOnTheDesktopOfTheUser()
    {
        _box.Sandbox.AllowRead(_box.Folder);

        Assert.Equal(Mismatch, await _box.RunAsync("desktop", UserDesktop.Name()));
    }

    [Fact]
    public async Task Child_CannotFindWindowsOfOtherPrograms()
    {
        _box.Sandbox.AllowRead(_box.Folder);
        var title = $"DeskKitSandboxTest-{Guid.NewGuid():N}";
        using var window = new UserDesktop.Window(title);

        Assert.Equal(NotFound, await _box.RunAsync("window", title));
    }

    [Fact]
    public async Task Child_CannotGoBackToTheDesktopOfTheUser()
    {
        _box.Sandbox.AllowRead(_box.Folder);

        Assert.NotEqual(0, await _box.RunAsync("user-desktop"));
    }

    // 建立沙箱的桌面時，這支程式要暫時換到別的視窗工作站。沒有換回來的話，之後的剪貼簿和新視窗都會跑到那邊
    [Fact]
    public async Task Start_LeavesThisProgramOnItsOwnDesktop()
    {
        _box.Sandbox.AllowRead(_box.Folder);
        var before = UserDesktop.Name();

        var codes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => _box.RunAsync("ok"), TestContext.Current.CancellationToken)));

        Assert.All(codes, code => Assert.Equal(0, code));
        Assert.Equal(before, UserDesktop.Name());
    }

    [Fact]
    public async Task Child_OverMemoryLimit_RunsOutOfMemory()
    {
        _box.Sandbox.AllowRead(_box.Folder);

        Assert.Equal(OutOfMemory, await _box.RunAsync(new SandboxLimits(300UL * 1024 * 1024), new Dictionary<string, string>(), "alloc", "600"));
    }

    [Fact]
    public async Task Kill_EndsChild()
    {
        _box.Sandbox.AllowRead(_box.Folder);
        using var child = _box.Sandbox.Start(_box.Child, ["sleep"], new Dictionary<string, string>(), new SandboxLimits(512UL * 1024 * 1024));
        Assert.False(child.Exited.IsCompleted);

        child.Kill();
        child.Kill();

        await child.Exited.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Pipe_OwnContainerCanConnect()
    {
        _box.Sandbox.AllowRead(_box.Folder);
        var name = $"DeskKitTest.{Guid.NewGuid():N}";
        await using var pipe = _box.Sandbox.CreatePipe(name);

        var child = _box.RunAsync("pipe", name);
        await pipe.WaitForConnectionAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        var received = new byte[1];
        await pipe.ReadExactlyAsync(received, TestContext.Current.CancellationToken);

        Assert.Equal(0, await child);
        Assert.Equal(1, received[0]);
    }

    [Fact]
    public async Task Pipe_OtherContainerCannotConnect()
    {
        var name = $"DeskKitTest.{Guid.NewGuid():N}";
        await using var pipe = _box.Sandbox.CreatePipe(name);
        var other = AppContainerSandbox.CreateOrOpen(SandboxFixture.NewName(), "DeskKit 沙箱測試", [SandboxCapability.InternetClient]);
        try
        {
            other.AllowRead(_box.Folder);
            using var child = other.Start(_box.Child, ["pipe", name], new Dictionary<string, string>(), new SandboxLimits(512UL * 1024 * 1024));

            Assert.Equal(AccessDenied, await child.Exited.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken));
        }
        finally
        {
            AppContainerSandbox.Delete(other.Name);
        }
    }

    [Fact]
    public void CreatePipe_NameTaken_Throws()
    {
        var name = $"DeskKitTest.{Guid.NewGuid():N}";
        using var taken = new NamedPipeServerStream(name, PipeDirection.InOut, 1);

        var error = Record.Exception(() => _box.Sandbox.CreatePipe(name));

        Assert.True(error is UnauthorizedAccessException or IOException, $"丟的是 {error?.GetType().Name ?? "沒有例外"}");
    }

    private sealed class TemporaryVariable : IDisposable
    {
        private readonly string? _before;

        public TemporaryVariable(string name, string value)
        {
            (Name, Value) = (name, value);
            _before = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        public string Name { get; }

        public string Value { get; }

        public void Dispose() => Environment.SetEnvironmentVariable(Name, _before);
    }
}
