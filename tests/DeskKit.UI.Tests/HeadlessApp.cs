using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace DeskKit.UI.Tests;

/// <summary>測試用的程式，照 README 的做法載入 DeskKit.UI 的樣式，不需要螢幕也不需要顯示卡。</summary>
internal sealed class HeadlessApp : Application
{
    // 整個測試專案共用一個，而且不關掉：測試結束時正好跑在它的執行緒上，關掉會卡住
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));

    // UseHeadlessDrawing 預設是 true，畫出來會是空白的
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<HeadlessApp>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new StyleInclude(baseUri: null) { Source = new Uri("avares://DeskKit.UI/Look/Styles.axaml") });
    }

    /// <summary>在畫面執行緒上執行測試。每次呼叫都是新的 <see cref="Application"/> 和 <see cref="Dispatcher"/>，所以一個測試只呼叫一次。</summary>
    public static Task Run(Action test) => Session.Dispatch(test, TestContext.Current.CancellationToken);

    /// <summary>在畫面執行緒上執行有 await 的測試，await 之後會回到畫面執行緒。</summary>
    public static Task RunAsync(Func<Task> test) => Session.Dispatch(async () =>
    {
        await test();
        return true;
    }, TestContext.Current.CancellationToken);

    /// <summary>
    /// 讓排進畫面執行緒的工作做完，直到條件成立。只能在 <see cref="RunAsync"/> 裡面用。
    /// 不是等固定的時間，測試的電腦很忙的時候才不會失敗。
    /// </summary>
    public static async Task Until(Func<bool> isDone)
    {
        var watch = Stopwatch.StartNew();
        do
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1), TimeProvider.System, TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
        }
        while (!isDone() && watch.Elapsed < TimeSpan.FromSeconds(30));

        Assert.True(isDone(), "等了 30 秒還沒好。");
    }

    /// <summary>
    /// 一直推動畫，直到條件成立，最多 <paramref name="seconds"/> 秒。動畫的時間是真的時間，測試的電腦很忙時，固定推幾次可能還沒跑完。
    /// 只能在 <see cref="Run"/> 裡面用。
    /// </summary>
    public static void PlayAnimationsUntil(Func<bool> isDone, int seconds = 5)
    {
        var watch = Stopwatch.StartNew();
        while (!isDone() && watch.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            RunDispatcherFor(TimeSpan.FromMilliseconds(20));
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(isDone(), $"動畫 {seconds} 秒還沒跑完。");
    }

    /// <summary>
    /// 從現在開始記下每一格畫出去的樣子，看得到的期間才記。值一變就記的話，會記到同一格裡改到一半、沒有畫出來的。
    /// 只能在 <see cref="Run"/> 裡面用。
    /// </summary>
    public static List<(double Opacity, double Y)> RecordFrames(Visual visual)
    {
        var frames = new List<(double, double)>();
        var window = TopLevel.GetTopLevel(visual)!;
        var compositor = ElementComposition.GetElementVisual(window)!.Compositor;
        compositor.RequestCompositionUpdate(Record);
        return frames;

        void Record()
        {
            if (visual.IsVisible) frames.Add((visual.Opacity, (visual.RenderTransform as TranslateTransform)?.Y ?? 0));
            if (TopLevel.GetTopLevel(visual) is not null) compositor.RequestCompositionUpdate(Record);
        }
    }

    /// <summary>讓畫面執行緒自己跑一段真的時間，期間到期的 <see cref="DispatcherTimer"/> 會觸發。只能在 <see cref="Run"/> 裡面用。</summary>
    // Avalonia 有時候用 16 ms 的 DispatcherTimer 排動畫的下一格，RunJobs 在沒有工作可做時不會觸發到期的 timer。
    // 用 Thread.Sleep 等的話，動畫可能停在半路。讓 dispatcher 自己跑這段時間，timer 才會觸發
    public static void RunDispatcherFor(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        using var stop = DispatcherTimer.RunOnce(() => frame.Continue = false, time);
        Dispatcher.UIThread.PushFrame(frame);
    }

    /// <summary>打開放了所有樣式的視窗來測試，失敗時也會關掉。</summary>
    public static Task OnGallery(Action<GalleryWindow> test) => Run(() =>
    {
        using var gallery = new GalleryWindow();
        gallery.Show();
        test(gallery);
    });
}
