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
        Assert.Equal(["第一行\n第二行", new string('內', 299) + "…", "更新 後"], system.Shown.Select(s => s.Body));
    });

    [Fact]
    public Task Toast_Body_KeepsAtMostTwoLines() => HeadlessApp.Run(() =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);

        service.Show(new Toast("1", "寄件者\n第二行", "主旨\r\n\r\n第一段\n第二段"));
        Dispatcher.UIThread.RunJobs();

        var shown = Assert.Single(system.Shown);
        Assert.Equal(("寄件者 第二行", "主旨\n第一段 第二段"), (shown.Title, shown.Body));
    });

    [Fact]
    public Task TextWithNothingVisible_StillShowsTheToast() => HeadlessApp.Run(() =>
    {
        // 標題是空的時候，Windows 把內文放在標題的位置。兩個都是空的就顯示程式名稱和「新通知」。在 Windows 11 用真的通知試過
        var system = new FakeNotifications();
        var service = new ToastService(system);

        service.Show(new Toast("1", "\u200B\u3164", "內文"));
        service.Show(new Toast("2", "", "\u2800"));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["", ""], system.Shown.Select(s => s.Title));
        Assert.Equal(["內文", ""], system.Shown.Select(s => s.Body));
    });

    [Theory]
    [InlineData("ms-resource:abc")]
    [InlineData("MS-Resource://x/y")]
    [InlineData(" \u200Bms-resource:")]
    public Task TextThatWindowsWouldLookUp_IsShownAsText(string text) => HeadlessApp.Run(() =>
    {
        // ms-resource: 開頭的是「去程式的資源裡找這個名稱」。找不到的話，Windows 把標題和內文都換成「新通知」，
        // 別人寄一封這種標題的信，使用者就看不到任何內容。前面加一個看不見的字元就當作一般文字，在 Windows 11 用真的通知試過
        var system = new FakeNotifications();
        var service = new ToastService(system);

        service.Show(new Toast("1", text, text));
        service.Show(new Toast("2", "x " + text.Trim(), "{abc}"));
        Dispatcher.UIThread.RunJobs();

        var visible = text.Trim(' ', '\u200B');
        Assert.Equal(["\u200B" + visible, "x " + visible], system.Shown.Select(s => s.Title));
        Assert.Equal(["\u200B" + visible, "{abc}"], system.Shown.Select(s => s.Body));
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
    public Task OnlyTheLast100Toasts_AreKept() => HeadlessApp.Run(() =>
    {
        // 從來不點通知的話，標題和內文會一直留在記憶體裡
        var system = new FakeNotifications();
        var service = new ToastService(system);
        for (var i = 1; i <= 100; i++)
            service.Show(new Toast($"{i}", $"{i}", ""));
        service.Show(new Toast("1", "1 又跳一次", "")); // 變成最新的，所以最舊的是 2
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(system.Log, l => l.StartsWith("close"));

        service.Show(new Toast("101", "101", ""));
        service.Show(new Toast("102", "102", ""));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["close 2", "close 3"], system.Log.Where(l => l.StartsWith("close")));

        // 忘記的就收不回來，再跳一次是新的。還記得的照常
        service.Withdraw("2");
        service.Withdraw("1");
        service.Show(new Toast("3", "3 又來了", ""));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["close 1", "show 103 3 又來了"], system.Log.TakeLast(2));
    });

    [Fact]
    public Task OldestToast_IsForgotten_EvenWhenItCannotBeClosed() => HeadlessApp.Run(() =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);
        var failures = new List<Exception>();
        service.Failed += failures.Add;
        for (var i = 1; i <= 100; i++)
            service.Show(new Toast($"{i}", $"{i}", ""));
        Dispatcher.UIThread.RunJobs();

        system.CloseError = new InvalidOperationException("現在不能收回");
        service.Show(new Toast("101", "101", ""));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("101", system.Shown[^1].Title);
        Assert.Equal([system.CloseError], failures);

        // 沒有忘記的話，之後每跳一則都會再失敗一次，而且越記越多
        system.CloseError = null;
        service.Show(new Toast("102", "102", ""));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["close 2"], system.Log.Where(l => l.StartsWith("close")));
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
    public Task Buttons_AreShownInOrder_WithCleanedText() => HeadlessApp.Run(() =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);

        service.Show(new Toast("1", "標題", "內文")
        {
            Buttons = [new("open", "在瀏覽器\r\n打開‮"), new("long", new string('長', 41)), new("res", "ms-resource:x")],
        });
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["actions 1 open=在瀏覽器 打開 | long=" + new string('長', 39) + "… | res=​ms-resource:x", "show 1 標題"], system.Log);
    });

    [Fact]
    public Task SameId_WithoutButtons_RemovesTheButtons() => HeadlessApp.Run(() =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);

        service.Show(new Toast("a", "一", "") { Buttons = [new("read", "標成已讀")] });
        service.Show(new Toast("a", "二", ""));
        service.Show(new Toast("a", "三", ""));
        service.Show(new Toast("b", "四", ""));
        Dispatcher.UIThread.RunJobs();

        // 沒有按鈕的通知不碰 SetActions，XML 才會和沒有按鈕功能時一樣
        Assert.Equal(["actions 1 read=標成已讀", "show 1 一", "actions 1", "show 1 二", "show 1 三", "show 2 四"], system.Log);
    });

    [Fact]
    public Task ButtonClicked_IsRaisedOnTheUiThread_AfterTheToastIsClosed() => HeadlessApp.RunAsync(async () =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system);
        var pressed = new List<(string Id, string Button, bool OnUiThread, bool Closed)>();
        var clicked = new List<string>();
        service.ButtonClicked += (id, button) => pressed.Add((id, button, Dispatcher.UIThread.CheckAccess(), system.Log[^1] == "close 1"));
        service.Clicked += clicked.Add;
        service.Show(new Toast("a", "一", "") { Buttons = [new("read", "標成已讀")] });
        Dispatcher.UIThread.RunJobs();

        // 系統不保證在哪個執行緒通知
        await Task.Run(() =>
        {
            system.ClickButton(system.Shown[0].Tag, "read");
            system.Complete(system.Shown[0].Tag, isActivated: false); // 使用者把通知滑掉
            system.ClickButton("不是這個類別跳的通知", "read");
            system.ClickButton(null, "read");
        }, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([("a", "read", true, true)], pressed);
        Assert.Empty(clicked);
    });

    [Fact]
    public Task ButtonOnAToastFromThePreviousRun_StillHasItsId() => HeadlessApp.Run(() =>
    {
        var before = new FakeNotifications();
        var after = new FakeNotifications();
        new ToastService(before).Show(new Toast("chat/42 中文", "標題", "內文") { Buttons = [new("read", "標成已讀")] });
        Dispatcher.UIThread.RunJobs();
        var pressed = new List<(string, string)>();
        new ToastService(after).ButtonClicked += (id, button) => pressed.Add((id, button));

        after.ClickButton(before.Shown.Single().Tag, "read");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([("chat/42 中文", "read")], pressed);
    });

    [Fact]
    public Task Buttons_AreLeftOut_WhereTheSystemCannotShowThem() => HeadlessApp.Run(() =>
    {
        var system = new FakeNotifications();
        var service = new ToastService(system, showsButtons: false);

        service.Show(new Toast("a", "一", "") { Buttons = [new("read", "標成已讀")] });
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["show 1 一"], system.Log);
    });

    [Fact]
    public Task InvalidButtons_AreRejected() => HeadlessApp.Run(() =>
    {
        var six = Enumerable.Range(1, 6).Select(i => new ToastButton($"{i}", $"{i}")).ToArray();
        foreach (var service in new[] { new ToastService(), new ToastService(new FakeNotifications()) })
        {
            Assert.Throws<ArgumentException>(() => service.Show(new Toast("a", "一", "") { Buttons = six }));
            Assert.Throws<ArgumentNullException>(() => service.Show(new Toast("a", "一", "") { Buttons = [null!] }));
            Assert.Throws<ArgumentNullException>(() => service.Show(new Toast("a", "一", "") { Buttons = [new(null!, "按")] }));
            Assert.Throws<ArgumentException>(() => service.Show(new Toast("a", "一", "") { Buttons = [new("", "按")] }));
            Assert.Throws<ArgumentNullException>(() => service.Show(new Toast("a", "一", "") { Buttons = [new("b", null!)] }));
            Assert.Throws<ArgumentException>(() => service.Show(new Toast("a", "一", "") { Buttons = [new("b", " ")] }));
            service.Show(new Toast("a", "一", "") { Buttons = six[..5] });
        }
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

        public Exception? CloseError { get; set; }

        public bool CreatesNothing { get; init; }

        public IReadOnlyDictionary<uint, INativeNotification> ActiveNotifications => throw new NotSupportedException();

        public INativeNotification? CreateNotification(string? category) => CreatesNothing ? null : new FakeNotification(this, ++_count);

        public void CloseAll() => throw new NotSupportedException();

        public void Click(string? tag) => Complete(tag, isActivated: true);

        // 套件實際的行為：按按鈕時 IsActivated 是 false，ActionTag 是按鈕的 Id
        public void ClickButton(string? tag, string button) => Complete(tag, isActivated: false, button);

        public void Complete(string? tag, bool isActivated, string? button = null) =>
            NotificationCompleted!(this, new NativeNotificationCompletedEventArgs { NotificationTag = tag, IsActivated = isActivated, ActionTag = button });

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

            public IReadOnlyList<NativeNotificationAction> Actions { get; private set; } = [];

            public void SetActions(IReadOnlyList<NativeNotificationAction> actions) =>
                owner.Do($"actions {id} {string.Join(" | ", actions.Select(a => $"{a.Tag}={a.Caption}"))}".TrimEnd(), () => Actions = [.. actions]);

            // 套件把標籤轉成 %XX 放進通知，點擊時再轉回來
            public void Show() => owner.Do($"show {id} {Title}", () => owner.Shown.Add((Uri.UnescapeDataString(Uri.EscapeDataString(Tag!)), Title, Message)));

            public void Close()
            {
                if (owner.CloseError is not null)
                    throw owner.CloseError;
                owner.Do($"close {id}", () => { });
            }
        }
    }
}
