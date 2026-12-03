using System.Runtime.Versioning;
using Microsoft.Win32;

namespace DeskKit.Platform.Tests;

// 除了 RealStartup 那個測試，其他都寫在 HKCU\Software 底下自己的亂數機碼，測完整個刪掉
[SupportedOSPlatform("windows")]
public sealed class WindowsStartupTests : IDisposable
{
    private const string App = "Test App";
    private const string Exe = @"C:\Programs\Test App\app.exe";

    private readonly string _testKey = $@"Software\DeskKitTests-{Guid.NewGuid():N}";

    private string RunKey => $@"{_testKey}\Run";

    private string ApprovedKey => $@"{_testKey}\StartupApproved\Run";

    public void Dispose()
    {
        if (OperatingSystem.IsWindows()) Registry.CurrentUser.DeleteSubKeyTree(_testKey, throwOnMissingSubKey: false);
    }

    [Fact]
    public void Startup_CanBeTurnedOnAndOff()
    {
        var startup = Create();
        Assert.False(startup.IsEnabled);

        startup.Set(true);
        Assert.True(startup.IsEnabled);

        startup.Set(false);
        Assert.False(startup.IsEnabled);
        Assert.Null(Read(RunKey, App));

        startup.Set(false);
        Assert.False(startup.IsEnabled);
    }

    // 第一個 byte 是奇數就是停用，後面的 bytes 是停用的時間
    [Theory]
    [InlineData(0x03)]
    [InlineData(0x07)]
    public void Startup_TurnedOffInTaskManager_IsSeenAsOff(byte state)
    {
        var startup = Create();
        startup.Set(true);

        Write(ApprovedKey, App, TaskManagerValue(state));

        Assert.False(startup.IsEnabled);
    }

    [Theory]
    [InlineData(0x02)]
    [InlineData(0x06)]
    public void Startup_AllowedInTaskManager_IsSeenAsOn(byte state)
    {
        var startup = Create();
        startup.Set(true);

        Write(ApprovedKey, App, TaskManagerValue(state));

        Assert.True(startup.IsEnabled);
    }

    [Fact]
    public void Startup_AllowedInTaskManager_ButNotRegistered_IsOff()
    {
        var startup = Create();

        Write(ApprovedKey, App, TaskManagerValue(0x02));

        Assert.False(startup.IsEnabled);
    }

    [Fact]
    public void Startup_TurnedOnAgain_ClearsTheTaskManagerBlock()
    {
        var startup = Create();
        startup.Set(true);
        Write(ApprovedKey, App, TaskManagerValue(0x03));

        startup.Set(true);

        Assert.True(startup.IsEnabled);
        Assert.Null(Read(ApprovedKey, App));
    }

    [Fact]
    public void TurningOff_AlsoRemovesTheTaskManagerEntry()
    {
        var startup = Create();
        startup.Set(true);
        Write(ApprovedKey, App, TaskManagerValue(0x03));

        startup.Set(false);

        Assert.Null(Read(RunKey, App));
        Assert.Null(Read(ApprovedKey, App));
    }

    [Fact]
    public void Startup_PathWithSpaces_IsQuoted()
    {
        Create(arguments: "--minimized --profile \"my own\"").Set(true);

        Assert.Equal($"\"{Exe}\" --minimized --profile \"my own\"", Read(RunKey, App));
    }

    [Fact]
    public void Startup_WithoutArguments_IsOnlyTheQuotedPath()
    {
        Create(arguments: "").Set(true);

        Assert.Equal($"\"{Exe}\"", Read(RunKey, App));
    }

    [Fact]
    public void TurningOn_WritesTheCurrentPath_EvenWhenItWasAlreadyOn()
    {
        Create(exe: @"C:\Old place\app.exe").Set(true);

        Create(exe: @"D:\New place\app.exe").Set(true);

        Assert.Equal(@"""D:\New place\app.exe"" --minimized", Read(RunKey, App));
    }

    [Fact]
    public void Entries_OfOtherPrograms_AreLeftAlone()
    {
        Write(RunKey, "Other", "other.exe");
        Write(ApprovedKey, "Other", TaskManagerValue(0x03));
        var startup = Create();

        startup.Set(true);
        startup.Set(false);

        Assert.Equal("other.exe", Read(RunKey, "Other"));
        Assert.Equal(TaskManagerValue(0x03), Read(ApprovedKey, "Other"));
    }

    [Fact]
    public void Command_LongerThanWindowsDocuments_IsExplained_AndNothingIsWritten()
    {
        var startup = Create(arguments: ArgumentsForLength(261));

        var ex = Assert.Throws<InvalidOperationException>(() => startup.Set(true));

        Assert.Contains("260", ex.Message);
        Assert.Null(Read(RunKey, App));
        startup.Set(false);
    }

    [Fact]
    public void Command_AsLongAsWindowsDocuments_IsWritten()
    {
        Create(arguments: ArgumentsForLength(260)).Set(true);

        Assert.Equal(260, Assert.IsType<string>(Read(RunKey, App)).Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("app.exe")]
    [InlineData(@"folder\app.exe")]
    [InlineData(@"\folder\app.exe")]
    [InlineData(@"C:app.exe")]
    [InlineData("\"C:\\folder\\app.exe\"")]
    [InlineData("C:\\folder\\app.exe\" \"C:\\other.exe")]
    [InlineData("C:\\folder\\app.exe\0.txt")]
    public void Path_ThatCouldStartAnotherProgram_IsRefused(string path)
    {
        SkipUnlessWindows();

        Assert.Throws<ArgumentException>("executablePath", () => Create(exe: path));
    }

    [Fact]
    public void Names_AndArguments_ThatTheRegistryWouldCutOff_AreRefused()
    {
        SkipUnlessWindows();

        Assert.Throws<ArgumentException>("appName", () => Create(app: ""));
        Assert.Throws<ArgumentException>("appName", () => Create(app: "a\0b"));
        Assert.Throws<ArgumentException>("arguments", () => Create(arguments: "--a\0b"));
    }

    [Fact]
    public void NullArguments_Throw()
    {
        SkipUnlessWindows();

        Assert.Throws<ArgumentNullException>("appName", () => Create(app: null!));
        Assert.Throws<ArgumentNullException>("executablePath", () => Create(exe: null!));
        Assert.Throws<ArgumentNullException>("arguments", () => Create(arguments: null!));
    }

    // 只有這個測試會寫進真正的開機啟動位置。路徑指到不存在的程式，萬一沒清到也不會有東西被啟動
    [Fact]
    public void RealStartup_UsesThePlacesWindowsReads()
    {
        SkipUnlessWindows();
        const string realRun = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string realApproved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        var app = $"DeskKitTests-{Guid.NewGuid():N}";
        var exe = $@"C:\{app}\does-not-exist.exe";
        var startup = new WindowsStartup(app, exe, "--test");

        try
        {
            Assert.False(startup.IsEnabled);

            startup.Set(true);
            Assert.Equal($"\"{exe}\" --test", Read(realRun, app));
            Assert.True(startup.IsEnabled);

            Write(realApproved, app, TaskManagerValue(0x03));
            Assert.False(startup.IsEnabled);

            startup.Set(false);
            Assert.Null(Read(realRun, app));
            Assert.Null(Read(realApproved, app));
        }
        finally
        {
            Remove(realRun, app);
            Remove(realApproved, app);
        }
    }

    [Fact]
    public void OtherSystems_AreNotSupported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "這裡檢查的是 Windows 以外的系統");

        Assert.Throws<PlatformNotSupportedException>(() => new WindowsStartup("app", "/usr/bin/app", ""));
    }

    private static void SkipUnlessWindows() =>
        Assert.SkipUnless(OperatingSystem.IsWindows(), "開機啟動寫在 registry，只有 Windows 有");

    private WindowsStartup Create(string app = App, string exe = Exe, string arguments = "--minimized")
    {
        SkipUnlessWindows();
        return new WindowsStartup(app, exe, arguments, RunKey, ApprovedKey);
    }

    private static string ArgumentsForLength(int commandLength) => new('a', commandLength - Exe.Length - 3);

    private static byte[] TaskManagerValue(byte state) => [state, 0, 0, 0, 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0xDC, 0x01];

    private static object? Read(string key, string name)
    {
        using var opened = Registry.CurrentUser.OpenSubKey(key);
        return opened?.GetValue(name);
    }

    private static void Write(string key, string name, object value)
    {
        SkipUnlessWindows();
        using var opened = Registry.CurrentUser.CreateSubKey(key);
        opened.SetValue(name, value);
    }

    private static void Remove(string key, string name)
    {
        using var opened = Registry.CurrentUser.OpenSubKey(key, writable: true);
        opened?.DeleteValue(name, throwOnMissingValue: false);
    }
}
