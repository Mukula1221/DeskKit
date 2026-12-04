using Avalonia;
using Avalonia.Labs.Notifications;
using DeskKit.Platform;

namespace DeskKitSample;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
            return Run(args);

        // 兩個一起執行的話，會互相蓋掉設定，也會各跳一次通知
        using var instance = SingleInstance.TryStart("DeskKitSample", App.ShowWindow);
        return instance is null ? 0 : Run(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithAppNotifications(new AppNotificationOptions
        {
            AppName = "DeskKit 範例",
            AppUserModelId = "DeskKit.Sample",
            // 程式結束後，點舊的通知不會有反應，所以不要留下來
            ClearOnAppClose = true,
        });

    private static int Run(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
}
