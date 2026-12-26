using Avalonia;
using Avalonia.Labs.Notifications;
using Avalonia.Threading;
using DeskKit.UI.Mac;

namespace DeskKit.UI;

/// <summary>程式啟動時打開系統通知。</summary>
public static class ToastAppBuilderExtensions
{
    /// <summary>
    /// 打開系統通知，<see cref="ToastService"/> 才能用。Windows 用 Avalonia.Labs.Notifications，macOS 用 DeskKit 自己的做法，
    /// 因為那個套件在 macOS 收不回已經跳出來的通知，也沒有按鈕。
    /// </summary>
    /// <remarks>
    /// macOS 上程式要包成 <c>.app</c> 才能跳通知，不然 <see cref="ToastService.IsAvailable"/> 是 false。
    /// <c>AppName</c>、<c>AppUserModelId</c> 和 <c>Channels</c> 在 macOS 不會用到，通知上的名稱和圖示是 <c>.app</c> 的。
    /// </remarks>
    /// <param name="builder">程式的設定。</param>
    /// <param name="options">通知的選項。<c>ClearOnAppClose</c> 是 true 的話，程式正常結束時收回全部的通知。</param>
    /// <returns><paramref name="builder"/>，可以接著設定。</returns>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    public static AppBuilder WithToasts(this AppBuilder builder, AppNotificationOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);
        if (!OperatingSystem.IsMacOS()) return builder.WithAppNotifications(options);

        // 沒有包成 .app 時，macOS 會讓呼叫通知中心的程式當掉
        if (ObjC.BundleId is null) return builder;

        return builder.AfterSetup(_ =>
        {
            if (!OperatingSystem.IsMacOS()) return;

            var manager = new MacNotificationManager(new MacNotificationCenter());
            NativeNotificationManager.RegisterNativeNotificationManager(manager);
            if (options.ClearOnAppClose) Dispatcher.UIThread.ShutdownStarted += (_, _) => manager.CloseAll();
        });
    }
}
