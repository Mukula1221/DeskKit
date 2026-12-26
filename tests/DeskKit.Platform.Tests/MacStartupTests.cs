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

    [Fact]
    public void OtherSystems_AreNotSupported()
    {
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "這裡檢查的是 macOS 以外的系統");

        Assert.Throws<PlatformNotSupportedException>(() => new MacStartup(Label, _program, []));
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
