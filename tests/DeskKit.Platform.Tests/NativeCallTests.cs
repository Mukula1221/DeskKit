using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DeskKit.Platform.Tests;

public class NativeCallTests
{
    // 沒有標的話，在別的系統上編譯得過，執行到那裡才當掉
    [Fact]
    public void EveryClass_TellsTheCompilerThatItNeedsWindows()
    {
        var classes = typeof(WindowsSecretStore).Assembly.GetExportedTypes().Where(type => type.IsClass).ToList();

        Assert.Equal(["AppContainerSandbox", "ClientAreaAnimation", "SandboxedProcess", "SandboxLimits", "SingleInstance", "WakeMonitor", "WindowsSecretStore", "WindowsStartup"], classes.Select(type => type.Name).Order());
        Assert.All(classes, type => Assert.Equal("windows", type.GetCustomAttribute<SupportedOSPlatformAttribute>()?.PlatformName));
    }

    // 沒有這個限制的話，Windows 會先找程式旁邊的 DLL，別人放一個同名的就會被載入
    [Fact]
    public void SystemDlls_AreOnlyLoadedFromTheSystemFolder()
    {
        var calls = typeof(WindowsSecretStore).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(
                BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(method => method.Attributes.HasFlag(MethodAttributes.PinvokeImpl))
            .ToList();

        // 一個都沒找到代表這個測試的找法壞了，不是沒問題
        Assert.NotEmpty(calls);
        Assert.All(calls, call => Assert.Equal(
            DllImportSearchPath.System32,
            call.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>()?.Paths));
    }
}
