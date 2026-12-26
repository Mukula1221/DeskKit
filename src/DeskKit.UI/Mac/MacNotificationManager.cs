using System.Globalization;
using Avalonia.Labs.Notifications;
using Avalonia.Media.Imaging;

namespace DeskKit.UI.Mac;

/// <summary>
/// macOS 的 <see cref="INativeNotificationManager"/>，換掉 Avalonia.Labs.Notifications 自己的那一個。
/// 套件的在 macOS 收不回已經跳出來的通知、沒有按鈕也沒有聲音，使用者沒有允許時也不會說。
/// </summary>
internal sealed class MacNotificationManager : INativeNotificationManager
{
    // 使用者點了通知本身，不是上面的按鈕
    private const string Opened = "com.apple.UNNotificationDefaultActionIdentifier";

    private readonly IMacNotificationCenter _center;
    private readonly Dictionary<string, MacNotificationCategory> _categories = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private Task<bool>? _asking;
    private uint _count;

    public MacNotificationManager(IMacNotificationCenter center)
    {
        _center = center;
        center.Responded += (id, action) => NotificationCompleted?.Invoke(this, new NativeNotificationCompletedEventArgs
        {
            NotificationTag = id,
            IsActivated = action == Opened,
            ActionTag = action == Opened ? null : action,
        });
    }

    public event EventHandler<NativeNotificationCompletedEventArgs>? NotificationCompleted;

    /// <summary>一則通知跳不出來，在呼叫 <c>Show</c> 之後過一下才知道，在哪個執行緒觸發不一定。</summary>
    public event Action<Exception>? Failed
    {
        add => _center.Failed += value;
        remove => _center.Failed -= value;
    }

    /// <summary>通知都交給 macOS 記，這裡不留。</summary>
    public IReadOnlyDictionary<uint, INativeNotification> ActiveNotifications => throw new NotSupportedException("macOS 上沒有記錄還留著哪些通知。");

    public INativeNotification CreateNotification(string? category) => new MacNotification(this, ++_count);

    public void CloseAll() => _center.RemoveAll();

    // 使用者還沒回答時再問一次的話，macOS 會馬上回答「沒有允許」。所以還在問的時候，大家等同一個答案
    public Task<bool> RequestPermissionAsync()
    {
        lock (_gate)
        {
            if (_asking is not { IsCompleted: false }) _asking = _center.RequestPermissionAsync();
            return _asking;
        }
    }

    private void Show(MacNotification notification) => _center.Add(
        notification.Identifier, notification.Title ?? "", notification.Message ?? "", CategoryOf(notification.Actions));

    // macOS 的按鈕要先登記成一個種類，通知再說自己是哪一種。一樣的按鈕只登記一次
    private string? CategoryOf(IReadOnlyList<NativeNotificationAction> buttons)
    {
        if (buttons.Count == 0) return null;

        // 帶著長度，內容有什麼字都不會和別組混在一起
        var id = string.Concat(buttons.Select(b => string.Create(CultureInfo.InvariantCulture, $"{b.Tag.Length}:{b.Tag}{b.Caption.Length}:{b.Caption}")));
        if (_categories.TryAdd(id, new MacNotificationCategory(id, [.. buttons.Select(b => (b.Tag, b.Caption))])))
            _center.SetCategories(_categories.Values);
        return id;
    }

    private sealed class MacNotification(MacNotificationManager manager, uint id) : INativeNotification
    {
        public uint Id => id;

        public string Category => "";

        /// <summary>macOS 用這個名稱認通知。有 <see cref="Tag"/> 就用它，程式重新啟動之後才認得以前跳的。</summary>
        public string Identifier => Tag ?? id.ToString(CultureInfo.InvariantCulture);

        public string? Title { get; set; }

        public string? Tag { get; set; }

        public string? Message { get; set; }

        public TimeSpan? Expiration { get; set; }

        public Bitmap? Icon { get; set; }

        public string? ReplyActionTag { get; set; }

        public IReadOnlyList<NativeNotificationAction> Actions { get; private set; } = [];

        public void SetActions(IReadOnlyList<NativeNotificationAction> actions) => Actions = [.. actions];

        public void Show() => manager.Show(this);

        public void Close() => manager._center.Remove(Identifier);
    }
}
