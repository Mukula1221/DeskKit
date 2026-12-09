using System.Runtime.Versioning;
using DeskKit.Platform.Sandbox;

namespace DeskKit.Platform.Tests;

/// <summary>
/// 一則沙箱測試用的 AppContainer，和一份複製到暫存資料夾的 SandboxChild。
/// 複製出去是為了只開放暫存資料夾給 AppContainer，不去改 repo 輸出資料夾的權限。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SandboxFixture : IDisposable
{
    public static readonly string Root = Path.Combine(Path.GetTempPath(), "DeskKitSandboxTests");

    private static readonly string[] ChildFiles = ["SandboxChild.exe", "SandboxChild.dll", "SandboxChild.runtimeconfig.json", "SandboxChild.deps.json"];

    // 刪暫存資料夾最多等 5 秒。電腦很忙時防毒軟體掃得比較久
    private const int DeleteAttempts = 20;
    private static readonly TimeSpan DeletePause = TimeSpan.FromMilliseconds(250);

    private readonly List<string> _folders = [];

    private SandboxFixture()
    {
        Folder = NewFolder();
        foreach (var file in ChildFiles)
            File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(Folder, file));
        Sandbox = AppContainerSandbox.CreateOrOpen(NewName(), "DeskKit 沙箱測試", [SandboxCapability.InternetClient]);
    }

    /// <summary>SandboxChild 所在的暫存資料夾，還沒開放給 AppContainer。</summary>
    public string Folder { get; }

    public AppContainerSandbox Sandbox { get; }

    public string Child => Path.Combine(Folder, "SandboxChild.exe");

    public static SandboxFixture Create()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "AppContainer 只有 Windows 有");
        return new SandboxFixture();
    }

    public static string NewName() => $"DeskKit.Test.{Guid.NewGuid():N}"[..25];

    /// <summary>在 <see cref="Root"/> 底下開一個新的空資料夾，<see cref="Dispose"/> 時刪掉。</summary>
    public string NewFolder()
    {
        var folder = Path.Combine(Root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        _folders.Add(folder);
        return folder;
    }

    /// <summary>執行 SandboxChild，等它結束，回傳結束代碼。</summary>
    public async Task<int> RunAsync(SandboxLimits limits, IReadOnlyDictionary<string, string> environment, params string[] arguments)
    {
        using var child = Sandbox.Start(Child, arguments, environment, limits);
        return await child.Exited.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
    }

    public Task<int> RunAsync(params string[] arguments) =>
        RunAsync(new SandboxLimits(512UL * 1024 * 1024), new Dictionary<string, string>(), arguments);

    public void Dispose()
    {
        AppContainerSandbox.Delete(Sandbox.Name);
        foreach (var folder in _folders)
            DeleteFolder(folder);
    }

    // SandboxChild 剛結束時，防毒軟體可能還開著它的 exe，等一下再刪
    private static void DeleteFolder(string folder)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception ex) when (attempt < DeleteAttempts && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(DeletePause);
            }
        }
    }
}
