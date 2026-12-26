using Avalonia;
using Avalonia.Labs.Notifications;
using DeskKit.Platform;
using DeskKit.UI;

namespace DeskKitSample;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // SingleInstance 只有 Windows 和 macOS 能用，其他系統照樣啟動，只是可以開好幾個
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
            return Run(args);

        SingleInstance? instance;
        try
        {
            // 兩個一起執行的話，會互相蓋掉設定，也會各跳一次通知。要在建立 AppBuilder 之前，第二個才能什麼都不準備就結束
            instance = SingleInstance.TryStart("DeskKitSample", App.ShowWindow);
        }
        catch (UnauthorizedAccessException error)
        {
            // 有人用另一個帳號執行了同一支程式。不說的話，使用者只會看到程式打不開
            App.StartProblem = error.Message;
            return Run(args);
        }

        using (instance)
            return instance is null ? 0 : Run(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithToasts(new AppNotificationOptions
        {
            AppName = "DeskKit 範例",
            AppUserModelId = "DeskKit.Sample",
            // 程式結束後，點舊的通知不會有反應，所以不要留下來
            ClearOnAppClose = true,
        });

    private static int Run(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
}
