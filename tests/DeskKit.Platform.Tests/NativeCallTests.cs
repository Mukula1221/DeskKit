using System.Reflection;
using System.Runtime.InteropServices;

namespace DeskKit.Platform.Tests;

public class NativeCallTests
{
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
