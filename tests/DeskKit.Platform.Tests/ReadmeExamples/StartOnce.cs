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
        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("目前只支援 Windows");
            return;
        }

        // 使用者又啟動一次時，通知已經在執行的這一個
        using var instance = SingleInstance.TryStart("MyApp", () => Console.WriteLine("使用者又啟動了一次"));
        if (instance is null)
            return;

        // 密碼隨時可能不見，例如使用者自己到認證管理員刪掉，所以每次都要準備好重新問
        var secrets = new WindowsSecretStore("MyApp");
        if (secrets.Read("password") is null)
        {
            Console.Write("請輸入密碼：");
            secrets.Write("password", Console.ReadLine() ?? "");
        }

        // 每次都重新讀，因為使用者可以在工作管理員改。要開啟的話呼叫 startup.Set(true)
        var startup = new WindowsStartup("MyApp", Environment.ProcessPath!, "--minimized");
        Console.WriteLine($"開機自動啟動：{startup.IsEnabled}");

        using var wake = new WakeMonitor(TimeProvider.System);
        wake.CameBack += () => Console.WriteLine("電腦醒來了，或網路恢復了，馬上重新連線");

        Console.WriteLine("按 Enter 結束");
        Console.ReadLine();
        #endregion
    }
}
