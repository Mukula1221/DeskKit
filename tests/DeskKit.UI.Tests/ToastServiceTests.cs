using Avalonia.Labs.Notifications;
using Avalonia.Threading;
using DeskKit.Core.Toasts;

namespace DeskKit.UI.Tests;

public sealed class ToastServiceTests
{
    [Fact]
    public Task Toast_TextIsAlwaysCleaned() => HeadlessApp.Run(() =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);

        service.Show(new Toast("1", "photo\u202Egpj.exe\u0007", "第一行\r\n第二行"));
        service.Show(new Toast("2", new string('標', 101), new string('內', 301)));
        service.Show(new Toast("1", "更新\u2066", "更新\t後"));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["photogpj.exe", new string('標', 99) + "…", "更新"], system.Shown.Select(s => s.Title));
        Assert.Equal(["第一行 第二行", new string('內', 299) + "…", "更新 後"], system.Shown.Select(s => s.Body));
    });

    [Fact]
    public Task CharactersThatWindowsRejects_DoNotStopTheToast() => HeadlessApp.Run(() =>
    {
        // XML 不能有 U+FFFE 和 U+FFFF，Windows 會拒絕整則通知。不處理的話，別人在標題放一個，使用者就收不到
        var system = new FakeNotifications();
        var service = new ToastService(system);

        service.Show(new Toast("1", "a\uFFFFb\uD83D", "c\uFFFEd"));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("a\uFFFDb\uFFFD", system.Shown.Single().Title);
        Assert.Equal("c\uFFFDd", system.Shown.Single().Body);
    });

    [Fact]
    public Task SameId_UpdatesTheSameToast_AndWithdrawRemovesIt() => HeadlessApp.Run(() =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);

        service.Show(new Toast("a", "一", ""));
        service.Show(new Toast("b", "二", ""));
        service.Show(new Toast("a", "三", ""));
        service.Withdraw("a");
        service.Withdraw("a");
        service.Withdraw("沒有跳過的");
        service.Show(new Toast("a", "四", ""));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["show 1 一", "show 2 二", "show 1 三", "close 1", "show 3 四"], system.Log);
    });

    [Fact]
    public Task CallsFromAnyThread_RunOnTheUiThread_InOrder() => HeadlessApp.RunAsync(async () =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);

        await Task.Run(() =>
        {
            for (var i = 0; i < 200; i++)
            {
                service.Show(new Toast("same", $"{i}", ""));
                service.Withdraw("same");
            }
        }, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Enumerable.Range(0, 200).SelectMany(i => new[] { $"show {i + 1} {i}", $"close {i + 1}" }), system.Log);
        Assert.True(system.OnlyUsedOnTheUiThread);
    });

    [Fact]
    public Task CallOnTheUiThread_DoesNotOvertakeEarlierCalls() => HeadlessApp.Run(() =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);

        // 背景執行緒的 Show 已經返回，畫面執行緒才呼叫 Withdraw。Withdraw 先執行的話，通知就一直留著
        var background = new Thread(() => service.Show(new Toast("a", "一", "")));
        background.Start();
        background.Join();
        service.Withdraw("a");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["show 1 一", "close 1"], system.Log);
    });

    [Fact]
    public Task Clicked_IsRaisedOnTheUiThread_WithTheId() => HeadlessApp.RunAsync(async () =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);
        var clicked = new List<(string Id, bool OnUiThread)>();
        service.Clicked += id => clicked.Add((id, Dispatcher.UIThread.CheckAccess()));
        foreach (var id in StrangeIds)
            service.Show(new Toast(id, "標題", "內文"));
        Dispatcher.UIThread.RunJobs();

        // 系統不保證在哪個執行緒通知
        await Task.Run(() =>
        {
            foreach (var shown in system.Shown)
                system.Click(shown.Tag);
            system.Complete(system.Shown[0].Tag, isActivated: false);
            system.Click("不是這個類別跳的通知");
            system.Click(null);
        }, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();

        // 分開比較：xunit 比較成對的字串時，會把看不見的字元當成不存在
        Assert.Equal(StrangeIds, clicked.Select(c => c.Id));
        Assert.All(clicked, c => Assert.True(c.OnUiThread));
    });

    [Fact]
    public Task ClickedToast_IsClosedAndForgotten_BeforeClickedIsRaised() => HeadlessApp.Run(() =>
    {
        // 套件會一直留著標題和內文，直到呼叫 Close，使用者點過了也一樣
        var system = new FakeNotifications();
        var service = new ToastService(system);
        var closedBefore = new List<bool>();
        service.Clicked += _ => closedBefore.Add(system.Log[^1] == "close 1");
        service.Show(new Toast("a", "一", ""));
        Dispatcher.UIThread.RunJobs();

        system.Click(system.Shown[0].Tag);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([true], closedBefore);

        service.Show(new Toast("a", "二", ""));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["show 1 一", "close 1", "show 2 二"], system.Log);
    });

    [Fact]
    public Task ToastShownAgainByTheClickHandler_StaysOnTheScreen() => HeadlessApp.Run(() =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);
        service.Clicked += id => service.Show(new Toast(id, "還有一則", ""));
        service.Show(new Toast("a", "一", ""));
        Dispatcher.UIThread.RunJobs();

        system.Click(system.Shown[0].Tag);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["show 1 一", "close 1", "show 2 還有一則"], system.Log);
    });

    [Fact]
    public Task Click_IsRaised_EvenWhenTheToastCannotBeClosed() => HeadlessApp.Run(() =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);
        var (clicked, failures) = (new List<string>(), new List<Exception>());
        service.Clicked += clicked.Add;
        service.Failed += failures.Add;
        service.Show(new Toast("a", "一", ""));
        Dispatcher.UIThread.RunJobs();

        system.Error = new InvalidOperationException("現在不能收回");
        system.Click(system.Shown[0].Tag);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["a"], clicked);
        Assert.Equal([system.Error], failures);
    });

    [Fact]
    public Task Tags_AreShort_AndDifferent() => HeadlessApp.Run(() =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);
        foreach (var id in StrangeIds)
            service.Show(new Toast(id, "標題", "內文"));
        Dispatcher.UIThread.RunJobs();

        // Windows 把標籤轉成 %XX 再放進通知，整則太長就不會顯示。試出來 8,000 個字可以，16,000 個不行
        Assert.All(system.Shown, s => Assert.InRange(Uri.EscapeDataString(s.Tag!).Length, 1, 2000));
        Assert.Equal(StrangeIds.Length, system.Shown.Select(s => s.Tag).Distinct().Count());
    });

    [Fact]
    public Task ClickOnAToastFromThePreviousRun_StillHasItsId() => HeadlessApp.Run(() =>
    {
        // 程式重新啟動後是新的 ToastService，但是上次的通知還留在通知中心
        var before = new FakeNotifications();
        var after = new FakeNotifications();
        new ToastService(before).Show(new Toast("chat/42 中文", "標題", "內文"));
        Dispatcher.UIThread.RunJobs();
        var clicked = new List<string>();
        new ToastService(after).Clicked += clicked.Add;

        after.Click(before.Shown.Single().Tag);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["chat/42 中文"], clicked);
    });

    [Fact]
    public Task Failure_IsReported_AndDoesNotStopTheNextToast() => HeadlessApp.Run(() =>
    {
        var system = new FakeNotifications { Error = new InvalidOperationException("系統說不行") };
        var service = new ToastService(system);
        var failures = new List<(Exception Error, bool OnUiThread)>();
        service.Failed += e => failures.Add((e, Dispatcher.UIThread.CheckAccess()));

        service.Show(new Toast("a", "一", ""));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal([(system.Error, true)], failures);

        system.Error = null;
        service.Show(new Toast("a", "二", ""));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("二", system.Shown.Single().Title);

        // 收回失敗的通知還在畫面上，所以要能再收回一次
        system.Error = new InvalidOperationException("現在不能收回");
        service.Withdraw("a");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, failures.Count);

        system.Error = null;
        service.Withdraw("a");
        Dispatcher.UIThread.RunJobs();
        Assert.EndsWith("close 2", system.Log[^1]);
    });

    [Fact]
    public Task NotificationThatIsNotCreated_IsAFailure() => HeadlessApp.Run(() =>
    {
        var service = new ToastService(new FakeNotifications { CreatesNothing = true });
        var failures = new List<Exception>();
        service.Failed += failures.Add;

        service.Show(new Toast("a", "一", ""));
        Dispatcher.UIThread.RunJobs();

        Assert.Single(failures);
    });

    [Fact]
    public Task Failure_GoesToTrace_WhenNobodyListens() => HeadlessApp.Run(() =>
    {
        using var trace = new TraceText();
        var service = new ToastService(new FakeNotifications { Error = new InvalidOperationException("系統說不行") });

        service.Show(new Toast("a", "一", ""));
        Dispatcher.UIThread.RunJobs();

        Assert.Contains("系統說不行", trace.Text);
    });

    [Fact]
    public Task WithoutNotifications_NothingHappens() => HeadlessApp.Run(() =>
    {
        // 測試的程式沒有呼叫 WithAppNotifications
        var service = new ToastService();
        service.Failed += _ => Assert.Fail("不能用不算失敗，IsAvailable 已經說明了。");

        Assert.False(service.IsAvailable);
        service.Show(new Toast("a", "一", ""));
        service.Withdraw("a");
        Dispatcher.UIThread.RunJobs();

        Assert.True(new ToastService(new FakeNotifications()).IsAvailable);
    });

    [Fact]
    public Task InvalidArguments_AreRejected() => HeadlessApp.Run(() =>
    {
        foreach (var service in new[] { new ToastService(), new ToastService(new FakeNotifications()) })
        {
            Assert.Throws<ArgumentNullException>(() => service.Show(null!));
            Assert.Throws<ArgumentNullException>(() => service.Show(new Toast(null!, "一", "")));
            Assert.Throws<ArgumentNullException>(() => service.Show(new Toast("a", null!, "")));
            Assert.Throws<ArgumentNullException>(() => service.Show(new Toast("a", "一", null!)));
            Assert.Throws<ArgumentException>(() => service.Show(new Toast("", "一", "")));
            Assert.Throws<ArgumentNullException>(() => service.Withdraw(null!));
            Assert.Throws<ArgumentException>(() => service.Withdraw(""));
        }
    });

    private static string[] StrangeIds =>
    [
        "1", "a;b=c&<>'\u0022%25", "中 文", "\r\n\u0000", "😀", "壞掉的\uD83D", "壞掉的\uD83E", "壞掉的\uFFFD", " ",
        new('長', 200), new('長', 201), new('長', 5000), new string('長', 5000) + "1", "id:1", "hash:1",
    ];

    /// <summary>假的系統通知，只記下被要求做什麼。</summary>
    private sealed class FakeNotifications : INativeNotificationManager
    {
        private uint _count;

        public event EventHandler<NativeNotificationCompletedEventArgs>? NotificationCompleted;

        public List<(string? Tag, string? Title, string? Body)> Shown { get; } = [];

        public List<string> Log { get; } = [];

        public bool OnlyUsedOnTheUiThread { get; private set; } = true;

        public Exception? Error { get; set; }

        public bool CreatesNothing { get; init; }

        public IReadOnlyDictionary<uint, INativeNotification> ActiveNotifications => throw new NotSupportedException();

        public INativeNotification? CreateNotification(string? category) => CreatesNothing ? null : new FakeNotification(this, ++_count);

        public void CloseAll() => throw new NotSupportedException();

        public void Click(string? tag) => Complete(tag, isActivated: true);

        public void Complete(string? tag, bool isActivated) =>
            NotificationCompleted!(this, new NativeNotificationCompletedEventArgs { NotificationTag = tag, IsActivated = isActivated });

        private void Do(string what, Action action)
        {
            OnlyUsedOnTheUiThread &= Dispatcher.UIThread.CheckAccess();
            if (Error is not null)
                throw Error;
            Log.Add(what);
            action();
        }

        private sealed class FakeNotification(FakeNotifications owner, uint id) : INativeNotification
        {
            public uint Id => id;

            public string Category => "";

            public string? Title { get; set; }

            public string? Tag { get; set; }

            public string? Message { get; set; }

            public TimeSpan? Expiration { get; set; }

            public Avalonia.Media.Imaging.Bitmap? Icon { get; set; }

            public string? ReplyActionTag { get; set; }

            public IReadOnlyList<NativeNotificationAction> Actions => [];

            public void SetActions(IReadOnlyList<NativeNotificationAction> actions) => throw new NotSupportedException();

            // 套件把標籤轉成 %XX 放進通知，點擊時再轉回來
            public void Show() => owner.Do($"show {id} {Title}", () => owner.Shown.Add((Uri.UnescapeDataString(Uri.EscapeDataString(Tag!)), Title, Message)));

            public void Close() => owner.Do($"close {id}", () => { });
        }
    }
}
