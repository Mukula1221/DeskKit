using Avalonia.Threading;
using DeskKit.Core.Toasts;
using DeskKit.UI.Mac;

namespace DeskKit.UI.Tests;

/// <summary><see cref="ToastService"/> 接上 macOS 的通知中心。通知中心是假的，真的要包成 .app 才能用。</summary>
public sealed class MacNotificationTests
{
    private const string Opened = "com.apple.UNNotificationDefaultActionIdentifier";

    [Fact]
    public Task ShowAndWithdraw_UseTheSameName() => HeadlessApp.Run(() =>
    {
        var (service, center) = Create();

        service.Show(new Toast("mail-1", "小明\u202E", "第一行\r\n第二行"));
        service.Show(new Toast("mail-1", "小明", "改過的內容"));
        service.Withdraw("mail-1");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["add id:mail-1 小明 第一行\n第二行", "add id:mail-1 小明 改過的內容", "remove id:mail-1"], center.Log);
    });

    // macOS 要顯示時會在畫面執行緒上問程式，慢一點回答就只收進通知中心，不跳出來。所以要等重畫圖示這類工作先做完
    [Fact]
    public Task Toasts_WaitUntilTheScreenIsIdle_AndStayInOrder() => HeadlessApp.Run(() =>
    {
        var (service, center) = Create();

        service.Show(new Toast("1", "一", ""));
        service.Withdraw("1");
        service.Show(new Toast("2", "二", ""));
        Dispatcher.UIThread.Post(() => center.Log.Add("重畫圖示"));
        Dispatcher.UIThread.Post(() => center.Log.Add("背景的工作"), DispatcherPriority.Background);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["重畫圖示", "背景的工作", "add id:1 一 ", "remove id:1", "add id:2 二 "], center.Log);
    });

    // 點了通知，或按了按鈕，都要先收掉那一則再通知程式
    [Fact]
    public Task Responses_BecomeClicks() => HeadlessApp.Run(() =>
    {
        var (service, center) = Create();
        var events = new List<string>();
        service.Clicked += id => events.Add($"click {id}（{center.Log[^1]}）");
        service.ButtonClicked += (id, button) => events.Add($"button {id} {button}（{center.Log[^1]}）");
        service.Show(new Toast("a", "一", ""));
        service.Show(new Toast("b", "二", "") { Buttons = [new ToastButton("read", "標成已讀")] });
        Dispatcher.UIThread.RunJobs();

        center.Respond("id:a", Opened);
        center.Respond("id:b", "read");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["click a（remove id:a）", "button b read（remove id:b）"], events);
    });

    // macOS 只認登記過的按鈕，要先登記再跳
    [Fact]
    public Task Buttons_AreRegisteredOnce_BeforeTheToast() => HeadlessApp.Run(() =>
    {
        var (service, center) = Create();
        ToastButton[] mail = [new("read", "標成已讀"), new("snooze", "稍後提醒")];

        service.Show(new Toast("1", "一", "") { Buttons = mail });
        service.Show(new Toast("2", "二", "") { Buttons = mail });
        service.Show(new Toast("3", "三", "") { Buttons = [new("read", "標成已讀")] });
        service.Show(new Toast("4", "四", ""));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(
            [
                "categories [read=標成已讀 snooze=稍後提醒]", "add id:1 一 ", "add id:2 二 ",
                "categories [read=標成已讀 snooze=稍後提醒] [read=標成已讀]", "add id:3 三 ", "add id:4 四 ",
            ],
            center.Log);
        Assert.Equal(center.CategoryOf["id:1"], center.CategoryOf["id:2"]);
        Assert.NotEqual(center.CategoryOf["id:1"], center.CategoryOf["id:3"]);
        Assert.Null(center.CategoryOf["id:4"]);
    });

    // 按鈕的字接在一起一樣，也不能當成同一種
    [Fact]
    public Task SimilarButtons_AreNotMixedUp() => HeadlessApp.Run(() =>
    {
        var (service, center) = Create();

        service.Show(new Toast("1", "一", "") { Buttons = [new("a", "b"), new("c", "d")] });
        service.Show(new Toast("2", "二", "") { Buttons = [new("a", "bc"), new("d", "d")] });
        service.Show(new Toast("3", "三", "") { Buttons = [new("ab", "c"), new("d", "d")] });
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(3, center.CategoryOf.Values.Distinct().Count());
    });

    // 使用者沒有允許時，macOS 過一下才說。在 macOS 的執行緒上說，要換到畫面執行緒
    [Fact]
    public Task FailureReportedLater_ReachesTheProgram_OnTheUiThread() => HeadlessApp.RunAsync(async () =>
    {
        var (service, center) = Create();
        var failures = new List<(Exception Error, bool OnUiThread)>();
        service.Failed += error => failures.Add((error, Dispatcher.UIThread.CheckAccess()));
        var error = new InvalidOperationException("沒有允許");

        await Task.Run(() => center.Fail(error), TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([(error, true)], failures);
    });

    [Fact]
    public Task Permission_ComesFromTheUser() => HeadlessApp.RunAsync(async () =>
    {
        var (service, center) = Create();

        var asking = service.RequestPermissionAsync();
        Assert.False(asking.IsCompleted, "使用者還沒回答");
        center.Answer.SetResult(false);

        Assert.False(await asking);
        Assert.False(await new ToastService(null).RequestPermissionAsync());
    });

    // 使用者還沒回答時再問一次的話，macOS 會馬上回答「沒有允許」，程式會以為使用者不准
    [Fact]
    public Task Permission_IsAskedOnlyOnce_UntilTheUserAnswers() => HeadlessApp.RunAsync(async () =>
    {
        var (service, center) = Create();

        var first = service.RequestPermissionAsync();
        var second = service.RequestPermissionAsync();
        Assert.Equal(1, center.Asked);
        center.Answer.SetResult(true);
        Assert.True(await first);
        Assert.True(await second);

        // 使用者之後可能到系統設定改過，要重新問 macOS
        center.Answer = new();
        center.Answer.SetResult(false);
        Assert.False(await service.RequestPermissionAsync());
        Assert.Equal(2, center.Asked);
    });

    [Fact]
    public Task ClosingTheProgram_RemovesEverything() => HeadlessApp.Run(() =>
    {
        var center = new FakeCenter();

        new MacNotificationManager(center).CloseAll();

        Assert.Equal(["remove all"], center.Log);
    });

    private static (ToastService Service, FakeCenter Center) Create()
    {
        var center = new FakeCenter();
        return (new ToastService(new MacNotificationManager(center)), center);
    }

    private sealed class FakeCenter : IMacNotificationCenter
    {
        public event Action<string, string>? Responded;

        public event Action<Exception>? Failed;

        public List<string> Log { get; } = [];

        public Dictionary<string, string?> CategoryOf { get; } = [];

        public TaskCompletionSource<bool> Answer { get; set; } = new();

        public int Asked { get; private set; }

        public void Respond(string id, string action) => Responded!(id, action);

        public void Fail(Exception error) => Failed!(error);

        public void SetCategories(IReadOnlyCollection<MacNotificationCategory> categories) => Log.Add(
            $"categories {string.Join(' ', categories.Select(c => $"[{string.Join(' ', c.Buttons.Select(b => $"{b.Id}={b.Text}"))}]"))}");

        public void Add(string id, string title, string body, string? category)
        {
            Log.Add($"add {id} {title} {body}");
            CategoryOf[id] = category;
        }

        public void Remove(string id) => Log.Add($"remove {id}");

        public void RemoveAll() => Log.Add("remove all");

        public Task<bool> RequestPermissionAsync()
        {
            Asked++;
            return Answer.Task;
        }
    }
}
