using System.Runtime.Versioning;

namespace DeskKit.Platform.Tests;

[SupportedOSPlatform("windows")]
public sealed class ClientAreaAnimationTests
{
    [Fact]
    public void ReadsTheSetting_AndCanBeDisposedTwice()
    {
        var setting = new ClientAreaAnimation();

        // 這台電腦開或關都可以，只要讀得到而且不丟例外
        _ = setting.IsOn;

        setting.Dispose();
        setting.Dispose();
    }
}
