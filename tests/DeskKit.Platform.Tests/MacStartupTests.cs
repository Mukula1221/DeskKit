using System.Diagnostics;
using System.Runtime.Versioning;
using System.Xml;
using System.Xml.Linq;

namespace DeskKit.Platform.Tests;

// 只有讀寫檔案，所以除了真正的位置，其他的在每個系統都測
[SupportedOSPlatform("macos")]
public sealed class MacStartupTests : IDisposable
{
    private const string Label = "com.example.myapp";

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("deskkit-startup-");
    private readonly string _program = OperatingSystem.IsWindows() ? @"C:\Apps\My App\MyApp" : "/Applications/My App.app/Contents/MacOS/MyApp";

    private string Folder => Path.Combine(_root.FullName, "LaunchAgents");

    private string File => Path.Combine(Folder, $"{Label}.plist");

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void Startup_CanBeTurnedOnAndOff()
    {
        var startup = Create();
        Assert.False(startup.IsEnabled);

        startup.Set(true);
        startup.Set(true);
        Assert.True(startup.IsEnabled);
        Assert.True(Create().IsEnabled);

        startup.Set(false);
        startup.Set(false);
        Assert.False(startup.IsEnabled);
        Assert.Empty(Directory.EnumerateFiles(Folder));
    }

    [Fact]
    public void Settings_StartTheProgramAtLogin_WithEachArgumentAsIs()
    {
        Create(["--background", "--data-folder", "/Users/me/A & B <x> \"y\""]).Set(true);

        var settings = Read();
        Assert.Equal(Label, settings["Label"].Value);
        Assert.Equal([_program, "--background", "--data-folder", "/Users/me/A & B <x> \"y\""], settings["ProgramArguments"].Elements().Select(part => part.Value));
        Assert.Equal("true", settings["RunAtLoad"].Name);
        Assert.Equal("Aqua", settings["LimitLoadToSessionType"].Value);
        Assert.Equal("true", settings["AbandonProcessGroup"].Name);
        Assert.False(settings.ContainsKey("AssociatedBundleIdentifiers"));
    }

    [Fact]
    public void BundleId_IsWritten_SoSystemSettingsShowsTheApp()
    {
        Create(bundleId: "com.example.bundle").Set(true);

        Assert.Equal("com.example.bundle", Read()["AssociatedBundleIdentifiers"].Value);
    }

    // 程式換了位置之後再打開一次，要換成新的位置
    [Fact]
    public void TurningOn_WritesTheCurrentPath_EvenWhenItWasAlreadyOn()
    {
        Directory.CreateDirectory(Folder);
        System.IO.File.WriteAllText(File, "舊的內容");

        Create().Set(true);

        Assert.Equal(_program, Read()["ProgramArguments"].Elements().First().Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("../evil")]
    [InlineData(".hidden")]
    [InlineData("名稱")]
    [InlineData("a b")]
    public void Label_ThatIsNotAPlainName_IsRefused(string label) =>
        Assert.Throws<ArgumentException>("label", () => new MacStartup(label, _program, [], null, Folder));

    [Fact]
    public void Path_ThatIsNotComplete_IsRefused() =>
        Assert.Throws<ArgumentException>("executablePath", () => new MacStartup(Label, "MyApp", [], null, Folder));

    [Fact]
    public void NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>("label", () => new MacStartup(null!, _program, [], null, Folder));
        Assert.Throws<ArgumentNullException>("executablePath", () => new MacStartup(Label, null!, [], null, Folder));
        Assert.Throws<ArgumentNullException>("arguments", () => new MacStartup(Label, _program, null!, null, Folder));
    }

    [Fact]
    public void MacOS_AcceptsTheSettings()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "plutil 只有 macOS 有");
        Create(["--background"], "com.example.bundle").Set(true);

        using var check = Process.Start(new ProcessStartInfo("/usr/bin/plutil", ["-lint", File]) { RedirectStandardOutput = true })!;
        var printed = check.StandardOutput.ReadToEnd();
        check.WaitForExit();

        Assert.True(check.ExitCode == 0, printed);
    }

    // 更新時程式先結束，再由它開的更新工具換上新版。沒有設定的話，macOS 會把留下來的一起關掉，更新就停在一半
    [Fact]
    public async Task Program_StartedAtLogin_CanLeaveAnotherProgramRunning()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "登入項目由 macOS 啟動");
        var program = Path.Combine(_root.FullName, "program.sh");
        var finished = Path.Combine(_root.FullName, "finished");
        System.IO.File.WriteAllText(program, "#!/bin/sh\n(sleep 2; touch \"$1\") &\n");
        System.IO.File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var label = $"com.example.deskkit-{Guid.NewGuid():N}";
        new MacStartup(label, program, [finished], null, Folder).Set(true);
        var user = $"gui/{Run("/usr/bin/id", "-u").Trim()}";

        // 和登入時一樣，由 macOS 照設定檔啟動
        Run("/bin/launchctl", "bootstrap", user, Path.Combine(Folder, $"{label}.plist"));
        try
        {
            for (var i = 0; i < 100 && !System.IO.File.Exists(finished); i++) await Task.Delay(100, TestContext.Current.CancellationToken);
            Assert.True(System.IO.File.Exists(finished), "程式結束之後，它開的另一個程式被關掉了");
        }
        finally
        {
            Run("/bin/launchctl", "bootout", $"{user}/{label}");
        }
    }

    [Fact]
    public void OtherSystems_AreNotSupported()
    {
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "這裡檢查的是 macOS 以外的系統");

        Assert.Throws<PlatformNotSupportedException>(() => new MacStartup(Label, _program, []));
    }

    private static string Run(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var printed = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{program} {string.Join(' ', arguments)}：{error}");
        return printed;
    }

    private MacStartup Create(IReadOnlyList<string>? arguments = null, string? bundleId = null) => new(Label, _program, arguments ?? [], bundleId, Folder);

    // plist 的 dict 是一個 key 接著一個值
    private Dictionary<string, XElement> Read()
    {
        using var reader = XmlReader.Create(File, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
        var items = XDocument.Load(reader).Root!.Element("dict")!.Elements().ToList();
        return items.Chunk(2).ToDictionary(pair => pair[0].Value, pair => pair[1]);
    }
}
