using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using DeskKit.Core.Storage;
using DeskKit.Core.Work;
using DeskKit.UI;

namespace DeskKitSample;

internal sealed partial class App : Application
{
    private static volatile Window? _window;

    /// <summary>不能啟動的原因，由 <see cref="Program"/> 在畫面準備好之前設定。有的話只顯示原因，不做別的事。</summary>
    public static string? StartProblem { get; set; }

    /// <summary>使用者又啟動一次時呼叫，在背景執行緒。這時候可能還沒有視窗，那就不用做事，視窗等一下會自己出現。</summary>
    public static void ShowWindow()
    {
        // 可能是說明讀不到設定檔的視窗。不叫到前面的話，使用者再啟動幾次都不會看到任何反應
        if (_window is { } window)
            Dispatcher.UIThread.Post(() => BringToFront(window));
    }

    public static void BringToFront(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            Start(desktop);

        base.OnFrameworkInitializationCompleted();
    }

    private static void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (StartProblem is not null)
        {
            desktop.MainWindow = CreateMessage(StartProblem);
            return;
        }

        var file = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskKitSample", "settings.json");
        JsonStore<SampleSettings> settings;
        try
        {
            settings = new JsonStore<SampleSettings>(file, SampleSettings.Default);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // 不能改用預設值繼續執行，不然下次存檔會蓋掉使用者原本的設定
            desktop.MainWindow = _window = CreateMessage(
                $"讀不到設定檔，所以沒有啟動。可能有別的程式正開著這個檔案，關掉之後再啟動一次。\n\n{file}\n\n{error.Message}");
            return;
        }

        var toasts = new ToastService();

        // macOS 第一次要問使用者能不能跳通知，問過就不會再問。其他系統不用問
        _ = toasts.RequestPermissionAsync();
        var check = new DiskCheck(settings, toasts);
        var supervisor = new Supervisor(check.RunAsync, DiskCheck.Options, TimeProvider.System);

        desktop.MainWindow = _window = new MainWindow(settings, toasts, check, supervisor);

        // 視窗都關掉之後才會到這裡。要等檢查真的停下來，程式才能繼續收掉通知和其他東西。
        // 檢查不會等畫面執行緒，所以在這裡等不會卡死，最久等到 StopTimeout
        desktop.Exit += (_, _) => supervisor.DisposeAsync().AsTask().Wait();
        supervisor.Start();
    }

    private static Window CreateMessage(string text) => new()
    {
        Title = "DeskKit 範例",
        Width = 520,
        SizeToContent = SizeToContent.Height,
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24, 20) },
    };
}
