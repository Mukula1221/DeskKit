using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DeskKit.UI.Look;

/// <summary>東西出現時從哪個方向進來。</summary>
public enum EntranceKind
{
    /// <summary>沒有動畫。</summary>
    None,

    /// <summary>只淡入，83 ms。例如清單整份換掉。</summary>
    Fade,

    /// <summary>從下面 8 往上移並淡入，167 ms。例如換頁。</summary>
    Up,

    /// <summary>從右邊 16 往左移並淡入，250 ms。例如進入下一層的畫面。</summary>
    FromRight,

    /// <summary>從左邊 16 往右移並淡入，250 ms。例如返回上一層的畫面。</summary>
    FromLeft,
}

/// <summary>
/// 控制項變成看得到的時候跑一段進場動畫。只在視窗有 class <c>motion</c> 時跑（<see cref="LookManager.Motion"/>），
/// 所以 Windows 關掉「動畫效果」或測試時都不會動。只動 <c>Opacity</c> 和位移，不影響排版、捲動位置和焦點。
/// </summary>
/// <remarks>
/// 不用樣式的 <c>Style.Animations</c>：選取條件裡有 class 時，Avalonia 會把動畫掛到每一個同類型的控制項上等條件成立。
/// 用法：<c>&lt;Panel look:Entrance.Kind="Up" IsVisible="{Binding ShowsPage}"&gt;</c>，或在程式裡呼叫 <see cref="Play"/>。
/// 時間和 easing 照 Windows 11 的動態規範。只能在畫面執行緒使用。
/// </remarks>
public static class Entrance
{
    /// <summary>變成看得到時跑哪一種進場動畫。預設 <see cref="EntranceKind.None"/>。</summary>
    public static readonly AttachedProperty<EntranceKind> KindProperty =
        AvaloniaProperty.RegisterAttached<Visual, EntranceKind>("Kind", typeof(Entrance));

    /// <summary>
    /// 浮在內容上面的一條要不要放出來，例如勾選之後才有的工具列。變成 true 時從下面 16 往上移並淡入，變成 false 時往下移並淡出，
    /// 跑完才藏起來，和 <see cref="MessageBar"/> 一樣。中途改變的話從現在的樣子接著動。視窗沒有 class <c>motion</c> 時馬上放出來、馬上藏起來。
    /// <c>IsVisible</c> 由這個屬性管，一開始要自己寫 <c>False</c>。預設 false。
    /// </summary>
    /// <remarks>收起來的途中還按得到，連點兩下的第二下才不會落到後面的東西上。</remarks>
    public static readonly AttachedProperty<bool> IsOpenProperty =
        AvaloniaProperty.RegisterAttached<Visual, bool>("IsOpen", typeof(Entrance));

    // 控制項最近跑的那一段，用來停掉
    private static readonly AttachedProperty<CancellationTokenSource?> LatestProperty =
        AvaloniaProperty.RegisterAttached<Visual, CancellationTokenSource?>("Latest", typeof(Entrance));

    static Entrance()
    {
        KindProperty.Changed.AddClassHandler<Visual>((visual, e) =>
        {
            visual.PropertyChanged -= OnPropertyChanged;
            if (e.GetNewValue<EntranceKind>() != EntranceKind.None)
                visual.PropertyChanged += OnPropertyChanged;
        });
        IsOpenProperty.Changed.AddClassHandler<Visual>((visual, e) =>
        {
            if (e.GetNewValue<bool>()) Open(visual);
            else Close(visual);
        });
    }

    /// <summary>Windows 11 進場、離場用的減速曲線，和 CSS 的 <c>cubic-bezier(0,0,0,1)</c> 一樣。</summary>
    internal static Easing Decelerating { get; } = new SplineEasing(0, 0, 0, 1);

    /// <summary>取得 <see cref="KindProperty"/>。</summary>
    public static EntranceKind GetKind(Visual visual) => visual.GetValue(KindProperty);

    /// <summary>設定 <see cref="KindProperty"/>。</summary>
    public static void SetKind(Visual visual, EntranceKind value) => visual.SetValue(KindProperty, value);

    /// <summary>取得 <see cref="IsOpenProperty"/>。</summary>
    public static bool GetIsOpen(Visual visual) => visual.GetValue(IsOpenProperty);

    /// <summary>設定 <see cref="IsOpenProperty"/>。</summary>
    public static void SetIsOpen(Visual visual, bool value) => visual.SetValue(IsOpenProperty, value);

    /// <summary>
    /// 馬上跑一次進場動畫，前一次還沒跑完的話先停掉。視窗沒有 class <c>motion</c>、控制項還沒放進視窗，或
    /// <paramref name="kind"/> 是 <see cref="EntranceKind.None"/> 時什麼都不做。
    /// </summary>
    /// <param name="visual">要動的控制項。</param>
    /// <param name="kind">進場的方式。</param>
    public static void Play(Visual visual, EntranceKind kind)
    {
        ArgumentNullException.ThrowIfNull(visual);
        if (kind == EntranceKind.None || !HasMotion(visual))
            return;

        var (duration, x, y, easing) = kind switch
        {
            EntranceKind.Fade => (83, 0d, 0d, (Easing)new LinearEasing()),
            EntranceKind.Up => (167, 0d, 8d, Decelerating),
            EntranceKind.FromRight => (250, 16d, 0d, Decelerating),
            EntranceKind.FromLeft => (250, -16d, 0d, Decelerating),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "沒有這種進場方式。"),
        };
        _ = Run(visual, duration, easing, (0, x, y), (1, 0, 0));
    }

    /// <summary>視窗有沒有 class <c>motion</c>。控制項還沒放進視窗時是 false。</summary>
    internal static bool HasMotion(Visual visual) =>
        TopLevel.GetTopLevel(visual) is Window { } window && window.Classes.Contains("motion");

    /// <summary>放出來，看 <see cref="IsOpenProperty"/>。</summary>
    internal static void Open(Visual visual)
    {
        var from = visual.IsVisible ? Now(visual) : (0, 0, 16);
        Stop(visual);
        var moves = HasMotion(visual);
        Put(visual, moves ? from : (1, 0, 0));
        visual.IsVisible = true;

        // 藏著的時候內容變了、外面的大小也變了的話，Avalonia 只會重新量，不會重新排
        foreach (var inside in visual.GetVisualDescendants().OfType<Layoutable>())
            inside.InvalidateArrange();
        if (moves)
            _ = Run(visual, 167, Decelerating, from, (1, 0, 0), staysAtTheEnd: true);
    }

    /// <summary>收起來，看 <see cref="IsOpenProperty"/>。</summary>
    /// <param name="visual">要收起來的控制項。</param>
    /// <param name="isQuick">只淡出，不往下移，比較快讓出位置。</param>
    /// <param name="hidden">真的藏起來之後做的事。途中又放出來的話不做。</param>
    internal static void Close(Visual visual, bool isQuick = false, Action? hidden = null)
    {
        if (!visual.IsVisible || !HasMotion(visual))
        {
            Stop(visual);
            Hide();
            return;
        }

        // 跑完到真的藏起來之間還會畫一格，要停在終點，回到原本的樣子的話會閃一下
        var from = Now(visual);
        var exit = isQuick
            ? Run(visual, 83, new LinearEasing(), from, (0, from.X, from.Y), staysAtTheEnd: true)
            : Run(visual, 167, Decelerating, from, (0, 0, 8), staysAtTheEnd: true);
        var latest = visual.GetValue(LatestProperty);
        exit.ContinueWith(_ => Dispatcher.UIThread.Post(() =>
        {
            if (visual.GetValue(LatestProperty) == latest)
                Hide();
        }), TaskScheduler.Default);

        void Hide()
        {
            visual.IsVisible = false;
            Put(visual, (1, 0, 0));
            hidden?.Invoke();
        }
    }

    /// <summary>從 <paramref name="from"/> 的高度滑回原本的位置，停在那裡。</summary>
    internal static Task Settle(Visual visual, int milliseconds, double from)
    {
        Stop(visual);
        Put(visual, (1, 0, from));
        return Run(visual, milliseconds, Decelerating, (1, 0, from), (1, 0, 0), staysAtTheEnd: true);
    }

    /// <summary>停掉動畫，回到原本的樣子。</summary>
    internal static void Reset(Visual visual)
    {
        Stop(visual);
        Put(visual, (1, 0, 0));
    }

    /// <summary>現在往下移了多少。</summary>
    internal static double ShiftOf(Visual visual) => Now(visual).Y;

    private static (double Opacity, double X, double Y) Now(Visual visual) =>
        visual.RenderTransform is TranslateTransform shift ? (visual.Opacity, shift.X, shift.Y) : (visual.Opacity, 0, 0);

    // 動畫要到下一格才套用第一個值，所以起點要先直接寫進去
    internal static void Put(Visual visual, (double Opacity, double X, double Y) at)
    {
        visual.Opacity = at.Opacity;
        if (visual.RenderTransform is null && (at.X, at.Y) != (0, 0))
            visual.RenderTransform = new TranslateTransform();
        if (visual.RenderTransform is TranslateTransform shift)
            (shift.X, shift.Y) = (at.X, at.Y);
    }

    private static void Stop(Visual visual)
    {
        visual.GetValue(LatestProperty)?.Cancel();
        visual.SetValue(LatestProperty, null);
    }

    /// <summary>從 <paramref name="from"/> 動到 <paramref name="to"/>。跑完之後回到控制項自己的值，所以結束的值要和平常一樣，除非 <paramref name="staysAtTheEnd"/>。</summary>
    internal static Task Run(
        Visual visual, int milliseconds, Easing easing, (double Opacity, double X, double Y) from, (double Opacity, double X, double Y) to,
        bool staysAtTheEnd = false)
    {
        // 位移要有自己的 TranslateTransform，沒有的話 Avalonia 會另外包一層，蓋掉控制項原本的 RenderTransform
        visual.RenderTransform ??= new TranslateTransform();

        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(milliseconds),
            Easing = easing,
            FillMode = staysAtTheEnd ? FillMode.Both : FillMode.Backward,
            Children = { Frame(0, from), Frame(1, to) },
        };
        // 兩段疊在一起時，Avalonia 會在新的跑完之後把舊的從頭再跑一遍，看起來多閃一下
        visual.GetValue(LatestProperty)?.Cancel();
        var latest = new CancellationTokenSource();
        visual.SetValue(LatestProperty, latest);
        return animation.RunAsync(visual, latest.Token);

        static KeyFrame Frame(double cue, (double Opacity, double X, double Y) at) => new()
        {
            Cue = new Cue(cue),
            Setters =
            {
                new Setter(Visual.OpacityProperty, at.Opacity),
                new Setter(TranslateTransform.XProperty, at.X),
                new Setter(TranslateTransform.YProperty, at.Y),
            },
        };
    }

    private static void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.IsVisibleProperty && e.GetNewValue<bool>() && sender is Visual visual)
            Play(visual, GetKind(visual));
    }
}
