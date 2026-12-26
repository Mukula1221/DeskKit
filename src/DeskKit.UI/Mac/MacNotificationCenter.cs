using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DeskKit.UI.Mac;

/// <summary>一種通知有哪些按鈕。</summary>
/// <param name="Id">這一種的名稱，通知用它說自己是哪一種。</param>
/// <param name="Buttons">按鈕的 Id 和文字，由左到右。</param>
internal sealed record MacNotificationCategory(string Id, IReadOnlyList<(string Id, string Text)> Buttons);

/// <summary>macOS 的通知中心。可以從任何執行緒呼叫，事件在哪個執行緒觸發不一定。測試換成假的。</summary>
internal interface IMacNotificationCenter
{
    /// <summary>使用者點了一則通知，或按了上面的按鈕。參數是通知和動作的名稱。</summary>
    event Action<string, string>? Responded;

    /// <summary>一則通知跳不出來，例如使用者沒有允許。呼叫 <see cref="Add"/> 之後過一下才知道。</summary>
    event Action<Exception>? Failed;

    /// <summary>登記所有的種類，會換掉上次登記的。要在用到那一種之前呼叫。</summary>
    void SetCategories(IReadOnlyCollection<MacNotificationCategory> categories);

    /// <summary>跳出一則通知，同一個名稱的會換掉。</summary>
    void Add(string id, string title, string body, string? category);

    /// <summary>收回一則通知，已經跳出來的和還沒跳的都算。</summary>
    void Remove(string id);

    /// <summary>收回這支程式全部的通知。</summary>
    void RemoveAll();

    /// <summary>問使用者能不能跳通知。以前問過的話不會再問，馬上回傳上次的答案。使用者還沒回答時不會完成。</summary>
    Task<bool> RequestPermissionAsync();
}

/// <summary>用 UserNotifications.framework 跳通知。整支程式只能建立一個。</summary>
[SupportedOSPlatform("macos")]
internal sealed class MacNotificationCenter : IMacNotificationCenter
{
    private const string Framework = "/System/Library/Frameworks/UserNotifications.framework/UserNotifications";

    // UNAuthorizationOptions：sound、alert
    private const int Permissions = 2 | 4;

    // UNNotificationPresentationOptions：sound、list、banner。沒有回答的話，程式的視窗開在最前面時 macOS 不會顯示通知
    private const int ShownWhileActive = 2 | 8 | 16;

    // macOS 只收得到函式的位置，沒辦法知道是哪個物件，所以記在這裡。整支程式只有一個
    private static MacNotificationCenter? _current;

    private static readonly nint Added = ObjC.Block(new BlockWithObject(OnAdded));
    private static readonly nint Answered = ObjC.Block(new BlockWithAnswer(OnAnswered));

    private readonly nint _center;
    private readonly List<TaskCompletionSource<bool>> _waiting = [];

    public MacNotificationCenter()
    {
        if (ObjC.BundleId is null) throw new InvalidOperationException("沒有包成 .app 的程式不能跳通知。");

        NativeLibrary.Load(Framework);
        _current = this;
        _center = ObjC.Send(ObjC.Class("UNUserNotificationCenter"), "currentNotificationCenter");
        ObjC.Send(_center, "setDelegate:", ObjC.Create(
            "DeskKitNotificationDelegate",
            "UNUserNotificationCenterDelegate",
            ("userNotificationCenter:willPresentNotification:withCompletionHandler:", "v@:@@@?", new CenterMethod(OnShowing)),
            ("userNotificationCenter:didReceiveNotificationResponse:withCompletionHandler:", "v@:@@@?", new CenterMethod(OnResponse))));
    }

    private delegate void CenterMethod(nint self, nint selector, nint center, nint subject, nint done);

    private delegate void Block(nint block);

    private delegate void BlockWithNumber(nint block, nint number);

    private delegate void BlockWithObject(nint block, nint error);

    private delegate void BlockWithAnswer(nint block, byte granted, nint error);

    public event Action<string, string>? Responded;

    public event Action<Exception>? Failed;

    public void SetCategories(IReadOnlyCollection<MacNotificationCategory> categories)
    {
        using var temporary = ObjC.TemporaryObjects();
        var set = ObjC.Send(ObjC.Send(ObjC.Class("NSMutableSet"), "alloc"), "init");
        foreach (var (id, buttons) in categories)
        {
            var actions = ObjC.Array(buttons.Select(button => WithText(button.Id, button.Text, (name, text) =>
                ObjC.Send(ObjC.Class("UNNotificationAction"), "actionWithIdentifier:title:options:", name, text, 0))));
            var intents = ObjC.Array([]);
            ObjC.Send(set, "addObject:", WithText(id, "", (name, _) =>
                ObjC.Send(ObjC.Class("UNNotificationCategory"), "categoryWithIdentifier:actions:intentIdentifiers:options:", name, actions, intents, 0)));
            ObjC.Release(intents);
            ObjC.Release(actions);
        }

        ObjC.Send(_center, "setNotificationCategories:", set);
        ObjC.Release(set);
    }

    public void Add(string id, string title, string body, string? category)
    {
        using var temporary = ObjC.TemporaryObjects();
        var content = ObjC.Send(ObjC.Send(ObjC.Class("UNMutableNotificationContent"), "alloc"), "init");
        WithText(title, body, (first, second) =>
        {
            ObjC.Send(content, "setTitle:", first);
            return ObjC.Send(content, "setBody:", second);
        });
        ObjC.Send(content, "setSound:", ObjC.Send(ObjC.Class("UNNotificationSound"), "defaultSound"));
        var request = WithText(id, category ?? "", (name, kind) =>
        {
            ObjC.Send(content, "setCategoryIdentifier:", kind);
            return ObjC.Send(ObjC.Class("UNNotificationRequest"), "requestWithIdentifier:content:trigger:", name, content, 0);
        });
        ObjC.Send(_center, "addNotificationRequest:withCompletionHandler:", request, Added);
        ObjC.Release(content);
    }

    public void Remove(string id)
    {
        using var temporary = ObjC.TemporaryObjects();
        var name = ObjC.Text(id);
        var names = ObjC.Array([name]);
        ObjC.Send(_center, "removePendingNotificationRequestsWithIdentifiers:", names);
        ObjC.Send(_center, "removeDeliveredNotificationsWithIdentifiers:", names);
        ObjC.Release(names);
        ObjC.Release(name);
    }

    public void RemoveAll()
    {
        using var temporary = ObjC.TemporaryObjects();
        ObjC.Send(_center, "removeAllPendingNotificationRequests");
        ObjC.Send(_center, "removeAllDeliveredNotifications");
    }

    public Task<bool> RequestPermissionAsync()
    {
        // 從 macOS 的執行緒完成，等的人不能接在那上面跑
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_waiting) _waiting.Add(answer);
        ObjC.Send(_center, "requestAuthorizationWithOptions:completionHandler:", Permissions, Answered);
        return answer.Task;
    }

    private static nint WithText(string first, string second, Func<nint, nint, nint> use)
    {
        var one = ObjC.Text(first);
        var two = ObjC.Text(second);
        try
        {
            return use(one, two);
        }
        finally
        {
            ObjC.Release(two);
            ObjC.Release(one);
        }
    }

    private static void OnAdded(nint block, nint error)
    {
        if (error != 0) _current?.Failed?.Invoke(Explain(error));
    }

    // 權限只有一份，一個回答就是大家的回答
    private static void OnAnswered(nint block, byte granted, nint error)
    {
        if (_current is not { } center) return;

        TaskCompletionSource<bool>[] waiting;
        lock (center._waiting)
        {
            waiting = [.. center._waiting];
            center._waiting.Clear();
        }

        foreach (var answer in waiting) answer.SetResult(granted != 0);
    }

    private static void OnShowing(nint self, nint selector, nint center, nint notification, nint done) =>
        ObjC.Invoker<BlockWithNumber>(done)(done, ShownWhileActive);

    private static void OnResponse(nint self, nint selector, nint center, nint response, nint done)
    {
        var request = ObjC.Send(ObjC.Send(response, "notification"), "request");
        var id = ObjC.TextOf(ObjC.Send(request, "identifier"));
        var action = ObjC.TextOf(ObjC.Send(response, "actionIdentifier"));
        if (id is not null && action is not null) _current?.Responded?.Invoke(id, action);

        // 一定要呼叫，不然 macOS 會以為程式還在處理
        ObjC.Invoker<Block>(done)(done);
    }

    // macOS 的說明不會有通知的標題和內文
    private static InvalidOperationException Explain(nint error) =>
        new($"macOS 沒有跳出通知：{ObjC.TextOf(ObjC.Send(error, "localizedDescription"))}（{ObjC.TextOf(ObjC.Send(error, "domain"))} {ObjC.Send(error, "code")}）");
}
