using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Animation.Easings;
using Avalonia.Threading;
using DeskKit.UI.Look;

namespace DeskKit.UI;

/// <summary>
/// 放在視窗下方的一行訊息，右邊有一個按鈕，例如「已封存　復原」。<see cref="Show"/> 之後過 <see cref="ShowFor"/> 自動關掉。
/// 滑鼠在上面，或鍵盤焦點在裡面（例如用 Tab 停在按鈕上）時不計時，離開後從頭算。關著時不佔位置。
/// 按按鈕會先關掉，再呼叫 <c>Show</c> 給的動作，動作丟的例外不接。只能在畫面執行緒使用。
/// 每次打開時，螢幕報讀程式會念出訊息，焦點不用移過來。
/// </summary>
public sealed class MessageBar : Control
{
    // 計時器的上限是 uint.MaxValue - 1 毫秒
    private static readonly TimeSpan MaxShowFor = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private readonly TimeProvider _time;
    private TimeSpan _showFor = TimeSpan.FromSeconds(5);
    private readonly TextBlock _text = new() { Classes = { "message" } };
    private readonly Button _button = new() { Classes = { "flat", "accent" } };
    private ITimer? _timer;
    private int _round;
    private int _closing;
    private Action? _action;

    /// <summary>建立關著的訊息列，用系統的時間計時。</summary>
    public MessageBar() : this(TimeProvider.System)
    {
    }

    internal MessageBar(TimeProvider time)
    {
        _time = time;
        IsVisible = false;

        // 文字一換，螢幕報讀程式就念出來，不用先把焦點移過來
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);

        var bar = new Border { Classes = { "messagebar" } };
        DockPanel.SetDock(_button, Dock.Right);
        bar.Child = new DockPanel { Children = { _button, _text } };
        LogicalChildren.Add(bar);
        VisualChildren.Add(bar);

        _button.Click += OnButtonClick;
    }

    /// <summary>
    /// <see cref="Show"/> 之後要開多久，預設 5 秒。下一次 <see cref="Show"/> 才會用到新的值。
    /// 不能是 0 或負的（包含 <see cref="Timeout.InfiniteTimeSpan"/>，不能設成永遠不關），也不能超過約 49 天。
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">設的值不在上面的範圍內。</exception>
    public TimeSpan ShowFor
    {
        get => _showFor;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxShowFor);
            _showFor = value;
        }
    }

    /// <summary>
    /// 按鈕的 tooltip，例如可以代替按鈕的快速鍵 <c>Ctrl+Z</c>。<c>null</c> 表示沒有 tooltip。
    /// 改了馬上套用，之後每次 <see cref="Show"/> 都沿用。只能在畫面執行緒設定。
    /// </summary>
    public string? ActionTip
    {
        get => ToolTip.GetTip(_button) as string;
        set => ToolTip.SetTip(_button, value);
    }

    /// <summary>現在有沒有開著。</summary>
    public bool IsOpen { get; private set; }

    /// <summary>顯示中的文字，關著時是 <c>null</c>。</summary>
    public string? Text { get; private set; }

    /// <summary>
    /// 打開訊息列。已經開著就換掉文字和按鈕，重新計時，舊的動作不會再被呼叫。
    /// </summary>
    /// <param name="text">一行訊息。</param>
    /// <param name="actionText">按鈕上的字。</param>
    /// <param name="action">按下按鈕時呼叫，這時訊息列已經關了。</param>
    /// <exception cref="ArgumentNullException">任何一個參數是 <c>null</c>。</exception>
    public void Show(string text, string actionText, Action action)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(actionText);
        ArgumentNullException.ThrowIfNull(action);

        Text = text;

        // 淡出途中又 Show 同一句話時，先清掉文字才算有變，螢幕報讀程式才會再念一次
        _text.Text = null;
        _text.Text = text;
        _button.Content = actionText;
        _action = action;
        var wasOpen = IsOpen;
        IsOpen = true;
        IsVisible = true;
        _closing++;

        // 已經開著時只換文字，不再滑一次
        if (!wasOpen && Entrance.HasMotion(this))
            _ = Entrance.Run(this, 167, Entrance.Decelerating, (0, 0, 16), (1, 0, 0));
        Restart();
    }

    /// <summary>
    /// 關掉訊息列，沒開著時什麼都不做。不會呼叫 <see cref="Show"/> 給的動作。<see cref="IsOpen"/> 馬上變成 false。
    /// 視窗有 class <c>motion</c> 時，淡出跑完才藏起來，沒有的話馬上藏起來。
    /// </summary>
    public void Close() => Close(byAction: false);

    private void Close(bool byAction)
    {
        var wasOpen = IsOpen;
        IsOpen = false;
        Text = null;
        _action = null;
        Stop();

        var closing = ++_closing;
        if (!wasOpen || !Entrance.HasMotion(this))
        {
            Hide();
            return;
        }

        // 自己到時間關掉的往下滑出去，按了按鈕的只淡出，比較快讓出位置
        var exit = byAction
            ? Entrance.Run(this, 83, new LinearEasing(), (1, 0, 0), (0, 0, 0))
            : Entrance.Run(this, 167, Entrance.Decelerating, (1, 0, 0), (0, 0, 8));
        exit.ContinueWith(_ => Dispatcher.UIThread.Post(() =>
        {
            // 淡出途中又 Show 了就不藏
            if (closing == _closing)
                Hide();
        }), TaskScheduler.Default);
    }

    // 淡出時文字還留著，藏起來才清掉
    private void Hide()
    {
        // 下次 Show 同一句話時文字才算有變，螢幕報讀程式才會再念一次
        _text.Text = null;
        IsVisible = false;
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPointerOverProperty || change.Property == IsKeyboardFocusWithinProperty)
            Restart();
    }

    private void OnButtonClick(object? sender, RoutedEventArgs e)
    {
        var action = _action;
        Close(byAction: true);
        action?.Invoke();
    }

    // 滑鼠或焦點離開時也會進來，所以每次都從頭算 ShowFor
    private void Restart()
    {
        Stop();
        if (!IsOpen || IsPointerOver || IsKeyboardFocusWithin)
            return;

        var round = ++_round;
        // 計時器在別的執行緒叫，要回到畫面執行緒才能動畫面。排隊期間重新計過或關掉的，round 對不上就不理
        _timer = _time.CreateTimer(_ => Dispatcher.UIThread.Post(() =>
        {
            if (round == _round)
                Close();
        }), null, ShowFor, Timeout.InfiniteTimeSpan);
    }

    private void Stop()
    {
        _round++;
        _timer?.Dispose();
        _timer = null;
    }
}
