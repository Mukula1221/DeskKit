using System.Runtime.Versioning;

namespace DeskKit.Platform.Tests;

[SupportedOSPlatform("windows")]
public sealed class ClientAreaAnimationTests
{
    [Fact]
    public void ReadsTheSetting_AndCanBeDisposedTwice()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "ClientAreaAnimation 目前只支援 Windows");
        var setting = new ClientAreaAnimation();

        // 這台電腦開或關都可以，只要讀得到而且不丟例外
        _ = setting.IsOn;

        setting.Dispose();
        setting.Dispose();
    }

    [Fact]
    public void OtherSystems_AreNotSupported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "這裡檢查的是 Windows 以外的系統");

        Assert.Throws<PlatformNotSupportedException>(() => new ClientAreaAnimation());
    }
}
