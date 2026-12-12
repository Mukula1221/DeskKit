using System.Runtime.Versioning;
using Microsoft.Win32;

namespace DeskKit.UI.Tests;

// 都寫在 HKCU\Software 底下自己的亂數機碼，測完整個刪掉，不動到真正的登記
[SupportedOSPlatform("windows")]
public sealed class ToastRegistrationTests : IDisposable
{
    private const string Name = "Test.App";
    private const string Exe = @"C:\Programs\Test App\app.exe";
    private const string Activator = "{8b5d9c2e-3f41-4a7b-9c0d-1e2f3a4b5c6d}";
    private const string Other = "{11111111-2222-3333-4444-555555555555}";

    private readonly string _testKey = $@"Software\DeskKitTests-{Guid.NewGuid():N}";

    private string NameKey => $@"{_testKey}\AppUserModelId\{Name}";

    private string ServerKey(string clsid) => $@"{_testKey}\CLSID\{clsid}";

    public void Dispose()
    {
        if (OperatingSystem.IsWindows()) Registry.CurrentUser.DeleteSubKeyTree(_testKey, throwOnMissingSubKey: false);
    }

    [Fact]
    public void Remove_DeletesTheNameAndItsActivator()
    {
        Register(Name, Activator, Exe);
        Register("Another.App", Other, @"C:\Programs\Another\another.exe");

        Assert.True(ToastRegistration.Remove(Name, null, _testKey));

        Assert.False(Exists(NameKey));
        Assert.False(Exists(ServerKey(Activator)));
        Assert.True(Exists($@"{_testKey}\AppUserModelId\Another.App"));
        Assert.True(Exists(ServerKey(Other)));
    }

    [Fact]
    public void Remove_WithoutRegistration_ReturnsFalse()
    {
        SkipUnlessWindows();
        Assert.False(ToastRegistration.Remove(Name, null, _testKey));
        Assert.False(Exists(_testKey));
    }

    // 路徑有引號的話，拿掉引號和後面的參數再交給 onlyIf
    [Theory]
    [InlineData(Exe)]
    [InlineData($"\"{Exe}\" -ToastActivated")]
    public void Remove_GivesTheProgramPath_AndKeepsBothWhenRefused(string server)
    {
        Register(Name, Activator, server);
        var seen = new List<string?>();

        Assert.False(ToastRegistration.Remove(Name, path =>
        {
            seen.Add(path);
            return false;
        }, _testKey));

        Assert.Equal([Exe], seen);
        Assert.True(Exists(NameKey));
        Assert.True(Exists(ServerKey(Activator)));
    }

    [Fact]
    public void Remove_WhenAllowed_DeletesBoth()
    {
        Register(Name, Activator, Exe);

        Assert.True(ToastRegistration.Remove(Name, path => path == Exe, _testKey));

        Assert.False(Exists(NameKey));
        Assert.False(Exists(ServerKey(Activator)));
    }

    // 沒有 CustomActivator，或它指的 CLSID 不見了：沒有路徑可以看
    [Theory]
    [InlineData(null)]
    [InlineData(Activator)]
    [InlineData("不是 GUID")]
    public void Remove_WithoutAServer_GivesNull(string? activator)
    {
        SkipUnlessWindows();
        using (var key = Registry.CurrentUser.CreateSubKey(NameKey))
        {
            if (activator is not null) key.SetValue("CustomActivator", activator);
        }

        var seen = new List<string?>();
        Assert.False(ToastRegistration.Remove(Name, path =>
        {
            seen.Add(path);
            return false;
        }, _testKey));
        Assert.Equal([null], seen);

        Assert.True(ToastRegistration.Remove(Name, null, _testKey));
        Assert.False(Exists(NameKey));
    }

    // 名稱是 registry 的一段路徑，有反斜線的話會刪到別的機碼
    [Theory]
    [InlineData("")]
    [InlineData(@"..\Other")]
    [InlineData(@"Test\App")]
    public void Remove_RejectsNamesThatAreNotOneKey(string name)
    {
        Assert.ThrowsAny<ArgumentException>(() => ToastRegistration.Remove(name, null, _testKey));
    }

    [Fact]
    public void OtherSystems_AreNotSupported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "這裡檢查的是 Windows 以外的系統");

        Assert.Throws<PlatformNotSupportedException>(() => ToastRegistration.Remove(Name, null, _testKey));
    }

    private static void SkipUnlessWindows() =>
        Assert.SkipUnless(OperatingSystem.IsWindows(), "系統通知的登記寫在 registry，只有 Windows 有");

    private void Register(string name, string clsid, string server)
    {
        SkipUnlessWindows();
        using (var key = Registry.CurrentUser.CreateSubKey($@"{_testKey}\AppUserModelId\{name}"))
        {
            key.SetValue("DisplayName", "Test App");
            key.SetValue("CustomActivator", clsid);
        }

        using var local = Registry.CurrentUser.CreateSubKey($@"{ServerKey(clsid)}\LocalServer32");
        local.SetValue("", server);
    }

    private static bool Exists(string key)
    {
        using var opened = Registry.CurrentUser.OpenSubKey(key);
        return opened is not null;
    }
}
