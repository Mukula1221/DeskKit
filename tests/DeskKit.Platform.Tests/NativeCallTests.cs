using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DeskKit.Platform.Tests;

public class NativeCallTests
{
    // 沒有標的話，在別的系統上編譯得過，執行到那裡才當掉
    [Fact]
    public void EveryClass_TellsTheCompilerWhereItWorks()
    {
        var classes = typeof(WindowsSecretStore).Assembly.GetExportedTypes().Where(type => type.IsClass);

        var systems = classes.OrderBy(type => type.Name, StringComparer.Ordinal).Select(
            type => $"{type.Name}: {string.Join(' ', type.GetCustomAttributes<SupportedOSPlatformAttribute>().Select(system => system.PlatformName).Order())}");

        Assert.Equal(
            [
                "AppContainerSandbox: windows",
                "ClientAreaAnimation: windows",
                "MacSecretStore: macos",
                "MacStartup: macos",
                "SandboxLimits: windows",
                "SandboxedProcess: windows",
                "SeatbeltSandbox: macos",
                "SingleInstance: macos windows",
                "WakeMonitor: macos windows",
                "WindowsSecretStore: windows",
                "WindowsStartup: windows",
            ],
            systems);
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

        // macOS 的寫完整路徑，不會去別的地方找。這兩個資料夾只有系統寫得進去
        string[] macFolders = ["/System/Library/Frameworks/", "/usr/lib/"];
        Assert.All(calls.Where(call => !macFolders.Any(folder => call.GetCustomAttribute<DllImportAttribute>()!.Value.StartsWith(folder, StringComparison.Ordinal))), call => Assert.Equal(
            DllImportSearchPath.System32,
            call.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>()?.Paths));
    }
}
