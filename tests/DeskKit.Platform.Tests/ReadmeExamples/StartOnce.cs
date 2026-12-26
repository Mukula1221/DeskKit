using DeskKit.Core.Secrets;
using DeskKit.Platform;

namespace DeskKit.Platform.Tests.ReadmeExamples;

/// <summary>
/// src/DeskKit.Platform/README.md 的範例。兩邊要一樣，由 Architecture.Tests 的 ReadmeTests 檢查。
/// 只編譯，不執行，因為會用固定的名稱動到使用者真正的認證管理員和開機啟動。
/// </summary>
internal static class StartOnce
{
    public static void Example()
    {
        #region README
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
        {
            Console.WriteLine("只支援 Windows 和 macOS");
            return;
        }

        // 使用者又啟動一次時，通知已經在執行的這一個
        using var instance = SingleInstance.TryStart("MyApp", () => Console.WriteLine("使用者又啟動了一次"));
        if (instance is null)
            return;

        using var wake = new WakeMonitor(TimeProvider.System);
        wake.CameBack += () => Console.WriteLine("電腦醒來了，或網路恢復了，馬上重新連線");

        // 名稱要包含伺服器。只叫 password 的話，設定裡的伺服器被換掉時，存過的密碼會送到新的那一台
        const string passwordName = "password@chat.example.com:443";

        // 密碼隨時可能不見，例如使用者自己到認證管理員或鑰匙圈刪掉，所以每次都要準備好重新問
        var secrets = OpenSecrets();
        if (secrets.Read(passwordName) is null)
        {
            Console.Write("請輸入密碼：");
            secrets.Write(passwordName, Console.ReadLine() ?? "");
        }

        // 每次都重新讀，因為使用者可以自己改。要開啟的話呼叫 startup.Set(true)
        var startup = OpenStartup();
        Console.WriteLine($"開機自動啟動：{startup.IsEnabled}");

        Console.WriteLine("按 Enter 結束");
        Console.ReadLine();

        // 兩個系統只有這兩個類別不一樣
        static ISecretStore OpenSecrets() =>
            OperatingSystem.IsWindows() ? new WindowsSecretStore("MyApp")
            : OperatingSystem.IsMacOS() ? new MacSecretStore("MyApp")
            : throw new PlatformNotSupportedException();

        static IStartupRegistration OpenStartup() =>
            OperatingSystem.IsWindows() ? new WindowsStartup("MyApp", Environment.ProcessPath!, "--minimized")
            : OperatingSystem.IsMacOS() ? new MacStartup("com.example.myapp", Environment.ProcessPath!, ["--minimized"])
            : throw new PlatformNotSupportedException();
        #endregion
    }
}
