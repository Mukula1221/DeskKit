using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using DeskKit.Core.Storage;
using DeskKit.Core.Work;
using DeskKit.UI;

namespace DeskKitSample;

internal sealed partial class App : Application
{
    private static volatile MainWindow? _window;

    /// <summary>使用者又啟動一次時呼叫，在背景執行緒。這時候可能還沒有視窗，那就不用做事，視窗等一下會自己出現。</summary>
    public static void ShowWindow()
    {
        if (_window is { } window)
            Dispatcher.UIThread.Post(window.BringToFront);
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskKitSample");
            var settings = new JsonStore<SampleSettings>(Path.Combine(folder, "settings.json"), SampleSettings.Default);
            var toasts = new ToastService();
            var check = new DiskCheck(settings, toasts);
            var supervisor = new Supervisor(check.RunAsync, DiskCheck.Options, TimeProvider.System);

            _window = new MainWindow(settings, toasts, check, supervisor);
            desktop.MainWindow = _window;

            // 視窗都關掉之後才會到這裡。要等檢查真的停下來，程式才能繼續收掉通知和其他東西。
            // 檢查不會等畫面執行緒，所以在這裡等不會卡死，最久等到 StopTimeout
            desktop.Exit += (_, _) => supervisor.DisposeAsync().AsTask().Wait();
            supervisor.Start();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
