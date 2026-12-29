using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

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
    }

    /// <summary>Windows 11 進場、離場用的減速曲線，和 CSS 的 <c>cubic-bezier(0,0,0,1)</c> 一樣。</summary>
    internal static Easing Decelerating { get; } = new SplineEasing(0, 0, 0, 1);

    /// <summary>取得 <see cref="KindProperty"/>。</summary>
    public static EntranceKind GetKind(Visual visual) => visual.GetValue(KindProperty);

    /// <summary>設定 <see cref="KindProperty"/>。</summary>
    public static void SetKind(Visual visual, EntranceKind value) => visual.SetValue(KindProperty, value);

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

    /// <summary>從 <paramref name="from"/> 動到 <paramref name="to"/>。跑完之後回到控制項自己的值，所以結束的值要和平常一樣。</summary>
    internal static Task Run(
        Visual visual, int milliseconds, Easing easing, (double Opacity, double X, double Y) from, (double Opacity, double X, double Y) to)
    {
        // 位移要有自己的 TranslateTransform，沒有的話 Avalonia 會另外包一層，蓋掉控制項原本的 RenderTransform
        visual.RenderTransform ??= new TranslateTransform();

        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(milliseconds),
            Easing = easing,
            FillMode = FillMode.Backward,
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
