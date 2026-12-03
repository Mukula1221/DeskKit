using Avalonia;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;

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

    /// <summary>在畫面執行緒上執行測試。</summary>
    public static Task Run(Action test) => Session.Dispatch(test, TestContext.Current.CancellationToken);

    /// <summary>打開放了所有樣式的視窗來測試，失敗時也會關掉。</summary>
    public static Task OnGallery(Action<GalleryWindow> test) => Run(() =>
    {
        using var gallery = new GalleryWindow();
        gallery.Show();
        test(gallery);
    });
}
