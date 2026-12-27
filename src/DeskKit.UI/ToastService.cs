using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Labs.Notifications;
using Avalonia.Threading;
using DeskKit.Core.Text;
using DeskKit.Core.Toasts;
using DeskKit.UI.Mac;

namespace DeskKit.UI;

/// <summary>
/// 跳出作業系統的通知。標題最多 100 字、一行，內文最多 300 字、2 行，都先經過 <see cref="DisplayText.Clean(string, int, int)"/>。
/// </summary>
/// <remarks>
/// <para>程式啟動時要先打開系統通知，不然 <see cref="IsAvailable"/> 是 false：</para>
/// <code>
/// AppBuilder.Configure&lt;App&gt;()
///     .UsePlatformDetect()
///     .WithToasts(new AppNotificationOptions { AppName = "我的程式", AppUserModelId = "MyCompany.MyApp" })
/// </code>
/// <para>
/// <c>AppName</c> 是通知上顯示的程式名稱。<c>AppUserModelId</c> 是 Windows 用來認程式的名稱，要固定。
/// 沒有指定的話是用執行檔的路徑算出來的，程式換位置就變成另一支程式。
/// 之後在 <c>Application.OnFrameworkInitializationCompleted</c> 建立一個 <see cref="ToastService"/>，整支程式共用。
/// </para>
/// <para>
/// <see cref="Show"/> 和 <see cref="Withdraw"/> 可以從任何執行緒呼叫，會馬上返回，再到畫面執行緒（UI thread）照呼叫的順序執行。
/// <see cref="Clicked"/>、<see cref="ButtonClicked"/> 和 <see cref="Failed"/> 都在畫面執行緒觸發。
/// </para>
/// <para>程式重新啟動之後，上次留在通知中心的通知（Windows，Avalonia.Labs.Notifications 12.2.0）：</para>
/// <list type="bullet">
/// <item>程式正在執行時去點，會觸發 <see cref="Clicked"/>，按按鈕會觸發 <see cref="ButtonClicked"/>。<see cref="Toast.Id"/> 超過 200 個字的例外，不會觸發。</item>
/// <item>程式正常結束之後去點，沒有反應，也不會啟動程式。</item>
/// <item>程式當掉之後去點，Windows 會用參數 <c>-Embedding</c> 啟動程式，接著觸發 <see cref="Clicked"/>。</item>
/// <item>不能用 <see cref="Withdraw"/> 收回，而且會被這次跳的通知一則一則取代。</item>
/// </list>
/// <para>不想留下舊的通知，就把 <c>AppNotificationOptions.ClearOnAppClose</c> 設成 true，程式正常結束時會全部清掉。</para>
/// <para>
/// 程式自己處理啟動參數的話，要認得 <c>-Embedding</c>，那是 Windows 因為使用者點了通知而啟動的，不是使用者打的。不能當成錯誤的參數結束程式。
/// </para>
/// <para>
/// <b>標題和內文別人可能看得到。</b>Windows 預設會在鎖定畫面顯示通知，坐在電腦前面的人不用登入就看得到。
/// Windows 還會把通知的內容存在自己的資料庫，沒有加密，<see cref="Core.Storage.EncryptedFile"/> 保護不到那一份。
/// 內容不能給別人看的話，通知只寫「有新訊息」，讓使用者打開程式再看。
/// </para>
/// <para>
/// <b>程式要裝在別人不能寫入的資料夾。</b>程式當掉之後點通知，是 Windows 照登記的路徑啟動程式，而 Avalonia.Labs.Notifications 登記路徑時沒有加引號。
/// 路徑是 <c>C:\Shared\My App\app.exe</c> 的話，Windows 會先試 <c>C:\Shared\My.exe</c>，能在那裡放檔案的人就能讓使用者執行別的程式。
/// 裝在使用者自己的資料夾或 <c>Program Files</c> 就沒有問題。
/// </para>
/// <para>只記得最近跳的 100 則。再多的話，最舊的會收回並忘記，不然一直沒有點的通知會越積越多。</para>
/// </remarks>
public sealed class ToastService : IToastService
{
    private const int MaxTitle = 100;
    private const int MaxBody = 300;
    private const int MaxBodyLines = 2;
    private const int MaxPlainId = 200;
    private const string PlainId = "id:";
    private const string HashedId = "hash:";
    private const int MaxToasts = 100;
    private const int MaxButtons = 5;
    private const int MaxButtonText = 40;

    private readonly INativeNotificationManager? _system;
    private readonly bool _showsButtons;

    // 照跳出來的順序，最舊的在前面。只在畫面執行緒上使用
    private readonly OrderedDictionary<string, INativeNotification> _toasts = [];

    /// <summary>在 Avalonia 啟動之後建立，太早建立的話 <see cref="IsAvailable"/> 會一直是 false。</summary>
    public ToastService() : this(NativeNotificationManager.Current, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
    {
    }

    // 給測試傳假的系統通知進來，null 代表不能用。按鈕只有 Windows 和 macOS 做好了，其他系統先不放
    internal ToastService(INativeNotificationManager? system, bool showsButtons = true)
    {
        _system = system;
        _showsButtons = showsButtons;
        if (system is not null)
            system.NotificationCompleted += OnCompleted;

        // macOS 過一下才知道有沒有跳出來，不在呼叫 Show 的時候丟例外
        if (system is MacNotificationManager mac)
            mac.Failed += error => Dispatcher.UIThread.Post(() => ReportFailure(() => ExceptionDispatchInfo.Throw(error)));
    }

    /// <summary>使用者點了一則通知，參數是 <see cref="Toast.Id"/>。在畫面執行緒觸發。這次執行跳的通知，觸發之前已經收掉了，不用再 <see cref="Withdraw"/>。</summary>
    public event Action<string>? Clicked;

    /// <summary>
    /// 使用者按了通知上的按鈕，參數是 <see cref="Toast.Id"/> 和 <see cref="ToastButton.Id"/>。在畫面執行緒觸發，不會同時觸發 <see cref="Clicked"/>。
    /// 這次執行跳的通知，觸發之前已經收掉了。程式重新啟動之後按上次留下的通知，和 <see cref="Clicked"/> 一樣也會觸發。
    /// </summary>
    public event Action<string, string>? ButtonClicked;

    /// <summary>
    /// 有一則通知跳不出來，或是收不回來。使用者可能因此漏掉訊息，所以程式應該用別的方式告訴他。在畫面執行緒觸發。
    /// 沒有人訂閱的話，寫到 <see cref="Trace"/>。
    /// </summary>
    public event Action<Exception>? Failed;

    /// <summary>
    /// 系統通知能不能用。false 的原因是程式啟動時沒有呼叫 <see cref="ToastAppBuilderExtensions.WithToasts"/>，或是這個作業系統不支援，
    /// 例如 macOS 上沒有包成 .app。使用者自己在系統設定裡關掉通知的話，還是 true。
    /// </summary>
    public bool IsAvailable => _system is not null;

    /// <summary>
    /// 問使用者能不能跳通知，回傳使用者有沒有允許。只有 macOS 要問：第一次呼叫時畫面右上角會出現詢問，使用者回答之後才完成。
    /// 之後再呼叫不會再問，馬上回傳現在的設定，使用者到系統設定改過也看得出來。其他系統回傳 <see cref="IsAvailable"/>。
    /// </summary>
    /// <remarks>程式啟動時就要呼叫。macOS 上使用者還沒有允許時，通知跳不出來，會觸發 <see cref="Failed"/>。可以從任何執行緒呼叫。</remarks>
    /// <returns>有允許是 true。</returns>
    public Task<bool> RequestPermissionAsync() =>
        _system is MacNotificationManager mac ? mac.RequestPermissionAsync() : Task.FromResult(IsAvailable);

    /// <summary>
    /// 跳出一則通知。同一個 <see cref="Toast.Id"/> 再呼叫一次，就是換掉原本那則的內容和按鈕。<see cref="IsAvailable"/> 是 false 時不做任何事。
    /// 可以從任何執行緒呼叫。
    /// </summary>
    /// <remarks>按鈕最多 5 個，文字整理成一行、最多 40 字。Windows 和 macOS 會顯示按鈕，其他系統照樣跳通知，但是沒有按鈕。</remarks>
    /// <param name="toast">通知的內容。標題、內文和按鈕的文字可以直接放外面來的文字。</param>
    /// <exception cref="ArgumentNullException"><paramref name="toast"/>，或裡面的任何一項是 null，包含按鈕和按鈕的 Id、文字。</exception>
    /// <exception cref="ArgumentException"><see cref="Toast.Id"/> 或按鈕的 Id 是空字串，按鈕的文字只有空白，或按鈕超過 5 個。</exception>
    public void Show(Toast toast)
    {
        ArgumentNullException.ThrowIfNull(toast);
        ArgumentException.ThrowIfNullOrEmpty(toast.Id);
        var title = Clean(toast.Title, MaxTitle);
        var body = Clean(toast.Body, MaxBody, MaxBodyLines);
        var buttons = ButtonsOf(toast);

        RunInOrder(system =>
        {
            if (!_toasts.TryGetValue(toast.Id, out var native))
            {
                native = system.CreateNotification(category: null) ?? throw new InvalidOperationException("系統沒有建立通知。");
                native.Tag = TagOf(toast.Id);
            }

            native.Title = title;
            native.Message = body;

            // 沒有按鈕的通知不碰按鈕，XML 才會和沒有按鈕功能的版本一樣。原本有按鈕的話要清掉
            if (buttons.Length > 0 || native.Actions.Count > 0)
                native.SetActions(buttons);
            native.Show();

            // 拿掉再放回去，才會排到最後面
            _toasts.Remove(toast.Id);
            _toasts.Add(toast.Id, native);
            if (_toasts.Count > MaxToasts)
            {
                // 先忘記再收回：收回失敗也要忘記，不然之後每跳一則都會再失敗一次，而且越積越多
                var oldest = _toasts.GetAt(0).Value;
                _toasts.RemoveAt(0);
                oldest.Close();
            }
        });
    }

    /// <summary>
    /// 收回一則通知，畫面上和通知中心裡的都拿掉。沒有這則通知時不做任何事。可以從任何執行緒呼叫。
    /// 使用者在別的地方看過內容之後也要呼叫，不然通知會留在通知中心，標題和內文也會一直留在程式的記憶體裡。
    /// </summary>
    /// <param name="id">要收回的 <see cref="Toast.Id"/>。</param>
    /// <exception cref="ArgumentNullException"><paramref name="id"/> 是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="id"/> 是空字串。</exception>
    public void Withdraw(string id)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);

        RunInOrder(_ => Close(id));
    }

    private NativeNotificationAction[] ButtonsOf(Toast toast)
    {
        var buttons = toast.Buttons;
        if (buttons.Count > MaxButtons)
            throw new ArgumentException($"按鈕最多 {MaxButtons} 個，Windows 不接受更多。", nameof(toast));

        foreach (var button in buttons)
        {
            ArgumentNullException.ThrowIfNull(button, nameof(toast));
            ArgumentException.ThrowIfNullOrEmpty(button.Id, nameof(toast));
            ArgumentException.ThrowIfNullOrWhiteSpace(button.Text, nameof(toast));
        }

        return _showsButtons ? [.. buttons.Select(b => new NativeNotificationAction(Clean(b.Text, MaxButtonText), b.Id))] : [];
    }

    // 寄信的人不能用標題讓使用者收不到通知，所以要避開 Windows 會特別處理的內容
    private static string Clean(string text, int maxLength, int maxLines = 1)
    {
        // XML 不能有這兩個字元，Windows 會拒絕整則通知
        var clean = DisplayText.Clean(text, maxLength, maxLines).Replace('\uFFFE', '\uFFFD').Replace('\uFFFF', '\uFFFD');

        // Windows 會把這個開頭當成資源的名稱去找，找不到就把整則的標題和內文都拿掉。前面多一個看不見的字元就是一般文字
        return clean.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase) ? "\u200B" + clean : clean;
    }

    /// <summary>
    /// 系統會把標籤放進通知，點擊時還回來。程式重新啟動後也要認得出是哪一則，所以直接放 Id。
    /// 太長的 Id 會讓整則通知超過 Windows 的限制，壞掉的字元還回來會變成別的，這兩種改放 hash。
    /// </summary>
    private static string TagOf(string id) =>
        id.Length <= MaxPlainId && Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(id)) == id
            ? PlainId + id
            : HashedId + Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(id.AsSpan())));

    // 先收回再忘記，收回失敗的話通知還在畫面上，之後要能再收回一次
    private void Close(string id)
    {
        if (_toasts.TryGetValue(id, out var native))
        {
            native.Close();
            _toasts.Remove(id);
        }
    }

    // 套件點整則時 IsActivated 是 true；按按鈕時 IsActivated 是 false，ActionTag 是按鈕的 Id；滑掉的話兩個都沒有
    private void OnCompleted(object? sender, NativeNotificationCompletedEventArgs e)
    {
        switch (e)
        {
            case { IsActivated: true, NotificationTag: { } tag }:
                Dispatcher.UIThread.Post(() => Answer(tag, id => Clicked?.Invoke(id)));
                break;
            case { IsActivated: false, ActionTag: { Length: > 0 } button, NotificationTag: { } tag }:
                Dispatcher.UIThread.Post(() => Answer(tag, id => ButtonClicked?.Invoke(id, button)));
                break;
        }
    }

    private void Answer(string tag, Action<string> raise)
    {
        var id = tag.StartsWith(PlainId, StringComparison.Ordinal) ? tag[PlainId.Length..] : _toasts.Keys.FirstOrDefault(i => TagOf(i) == tag);
        if (id is null)
            return;

        // 套件會一直留著標題和內文，直到呼叫 Close，點過了也一樣。
        // 要在觸發事件之前，訂閱的人在裡面再跳同一個 Id，才不會被收掉
        ReportFailure(() => Close(id));
        raise(id);
    }

    private void RunInOrder(Action<INativeNotificationManager> action)
    {
        if (_system is not { } system)
            return;

        // macOS 顯示通知之前會在畫面執行緒上問程式，十幾毫秒沒有回答就只收進通知中心，不跳出來。所以等別的工作都做完再送
        var priority = system is MacNotificationManager ? DispatcherPriority.ApplicationIdle : DispatcherPriority.Default;

        // 已經在畫面執行緒上也要排隊。直接執行的話，Withdraw 會跑到別的執行緒先呼叫的 Show 前面，通知就收不回來了
        Dispatcher.UIThread.Post(() => ReportFailure(() => action(system)), priority);
    }

    private void ReportFailure(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            // 通知跳不出來不能讓程式中斷，也不能沒有人知道
            if (Failed is { } failed)
                failed(e);
            else
                Trace.TraceError($"系統通知失敗：{e}");
        }
    }
}
