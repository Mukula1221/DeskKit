using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using DeskKit.Core.Look;

namespace DeskKit.UI.Look;

/// <summary>
/// 管理一個視窗的風格、明暗和主題色，使用者換外觀時不用重新打開視窗。
/// 一個視窗用一個 <see cref="LookManager"/>，有兩個視窗就建立兩個。
/// </summary>
/// <remarks>
/// <para>
/// 程式要先把 DeskKit 的樣式加進 <c>Application.Styles</c>，放在 <c>FluentTheme</c> 後面。漏掉的話顏色會變，但是
/// <c>Button.primary</c> 這些樣式不會有作用，也不會有錯誤訊息：
/// </para>
/// <code>
/// &lt;Application.Styles&gt;
///   &lt;FluentTheme /&gt;
///   &lt;StyleInclude Source="avares://DeskKit.UI/Look/Styles.axaml" /&gt;
/// &lt;/Application.Styles&gt;
/// </code>
/// <para>
/// 顏色放在視窗的資源裡，畫面可以直接用，會跟著外觀變，例如 <c>Background="{DynamicResource DeskKitPanelBrush}"</c>。
/// 名稱是 <c>DeskKit</c> 加上 <see cref="PaletteColors"/> 的屬性名稱，再加上 <c>Brush</c>。
/// 另外還有錯誤色 <c>DeskKitProblemBrush</c>，和狀態正常的綠色 <c>DeskKitOkBrush</c>（<see cref="Palette.Ok"/>）。
/// 讓使用者挑主題色的色塊用 <c>DeskKitSwatch</c> 加上 <see cref="AccentColor"/> 的名稱，再加上 <c>Brush</c>，例如 <c>DeskKitSwatchTealBrush</c>，是那個主題色在現在的明暗下的顏色。
/// </para>
/// <para>
/// 狀態圖示用 <c>Path</c> 加上 <c>status</c> 和 <c>ok</c>、<c>idle</c>、<c>attention</c>、<c>notloaded</c> 其中一個 class，
/// 例如 <c>&lt;Path Classes="status ok" /&gt;</c>。形狀和顏色都由樣式決定，所有畫面看起來一樣。
/// </para>
/// <para>
/// 風格用 class 表示：視窗會有 <c>deskkit</c>，加上 <c>cards</c>、<c>lines</c>、<c>compact</c> 其中一個。
/// 程式自己的樣式也可以用，例如 <c>Window.compact Border.mine</c>。
/// </para>
/// <para>
/// 只能在畫面執行緒（UI thread）上使用，視窗裡的顏色資源也一樣。從別的執行緒建立、呼叫 <see cref="Apply"/> 或讀取那些資源的顏色，
/// 會丟 <see cref="InvalidOperationException"/>，視窗不會有任何改變。要從別的執行緒換外觀，用 <c>Dispatcher.UIThread.Post</c>。
/// 只有 <see cref="Colors"/> 可以從別的執行緒讀，讀到的可能是換之前的顏色。
/// </para>
/// <para>視窗關閉後就不再管理，也不會讓關閉的視窗留在記憶體裡，所以可以留著 <see cref="LookManager"/> 不處理。</para>
/// <para>
/// 下拉選單、提示這些從視窗裡打開的小視窗，會跟著視窗的外觀。用 <c>Show</c> 或 <c>ShowDialog</c> 另外打開的 <see cref="Window"/> 不會，
/// 要替它建立自己的 <see cref="LookManager"/>。
/// </para>
/// <para>視窗裡的文字固定用灰階平滑，不會照 Windows 的 ClearType 設定。彩色平滑會讓小字帶一點橘色或藍色。</para>
/// </remarks>
public sealed class LookManager
{
    private Window? _window;
    private Appearance _appearance = Appearance.Default;

    /// <summary>
    /// 開始管理視窗的外觀，馬上套用 <see cref="Appearance.Default"/>。在視窗顯示之前或之後建立都可以，
    /// 但是<b>一定要在 <c>InitializeComponent()</c> 之後</b>。載入 XAML 可能會換掉視窗的資源，先建立的話顏色會跟著不見，而且沒有錯誤訊息。
    /// </summary>
    /// <param name="window">要管理的視窗。</param>
    /// <exception cref="ArgumentNullException"><paramref name="window"/> 是 null。</exception>
    /// <exception cref="InvalidOperationException">不是在畫面執行緒上呼叫。</exception>
    public LookManager(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        // 先套用再訂閱：在別的執行緒上會在這裡丟例外，失敗的 LookManager 才不會留在視窗的事件裡
        _window = window;
        Apply(Appearance.Default);
        window.ActualThemeVariantChanged += OnThemeVariantChanged;
        if (Application.Current?.PlatformSettings is { } platform)
            platform.ColorValuesChanged += OnColorValuesChanged;
        window.Closed += OnClosed;
    }

    /// <summary>視窗現在用的顏色。視窗關閉後是關閉前的顏色。</summary>
    public PaletteColors Colors { get; private set; } = Palette.Get(dark: false, Appearance.Default.Accent);

    /// <summary>
    /// 要不要有轉場動畫。開的時候視窗加 class <c>motion</c>，DeskKit 的轉場都只寫在 <c>:is(Window).motion</c> 底下。
    /// 預設關。程式照 Windows「動畫效果」的設定開關（<c>DeskKit.Platform</c> 的 <c>ClientAreaAnimation</c>），
    /// 測試保持關的，截圖才不會拍到變到一半的畫面。只能在畫面執行緒設定。
    /// </summary>
    public bool Motion
    {
        get => _window?.Classes.Contains("motion") ?? false;
        set => _window?.Classes.Set("motion", value);
    }

    /// <summary>
    /// 視窗底色要不要用 Windows 11 的 Mica 材質。開的時候視窗加 class <c>mica</c>，視窗底色變透明，
    /// Mica 從沒有畫底色的地方透出來。Windows 10、關掉透明效果、視窗不在前面時，系統會自動改成實色。
    /// 預設關。下拉選單這類小視窗不受影響。只能在畫面執行緒設定。
    /// </summary>
    public bool Mica
    {
        get => _window?.Classes.Contains("mica") ?? false;
        set
        {
            if (_window is not { } window)
                return;
            window.Classes.Set("mica", value);
            window.TransparencyLevelHint = value ? [WindowTransparencyLevel.Mica] : [];
        }
    }

    /// <summary>
    /// 換成指定的外觀，返回時視窗已經是新的顏色。<see cref="ColorMode.System"/> 會一直跟著程式的明暗，
    /// 程式沒有設定 <c>Application.RequestedThemeVariant</c> 的話就是跟著作業系統，視窗開著時系統改變也會馬上跟著變。
    /// 視窗關閉後呼叫不會做任何事。
    /// </summary>
    /// <param name="appearance">要套用的外觀。</param>
    /// <exception cref="ArgumentNullException"><paramref name="appearance"/> 是 null。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="appearance"/> 裡面有列舉沒定義的值。視窗維持原樣。</exception>
    /// <exception cref="InvalidOperationException">不是在畫面執行緒上呼叫。視窗維持原樣。</exception>
    public void Apply(Appearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        if (!Enum.IsDefined(appearance.Style) || !Enum.IsDefined(appearance.Mode) || !Enum.IsDefined(appearance.Accent))
            throw new ArgumentOutOfRangeException(nameof(appearance), appearance, "沒有這種外觀。");

        if (_window is not { } window)
            return;
        window.VerifyAccess();

        _appearance = appearance;
        window.Classes.Add("deskkit");
        foreach (var style in Enum.GetValues<LookStyle>())
            window.Classes.Set(style.ToString().ToLowerInvariant(), style == appearance.Style);

        window.RequestedThemeVariant = appearance.Mode switch
        {
            ColorMode.Light => ThemeVariant.Light,
            ColorMode.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
        ShowColors(window);
    }

    internal static bool IsDark(ThemeVariant? variant) =>
        variant is not null && (variant == ThemeVariant.Dark || IsDark(variant.InheritVariant));

    private void ShowColors(Window window)
    {
        var dark = IsDark(window.ActualThemeVariant);
        var system = SystemAccent();
        Colors = Palette.Get(dark, _appearance.Accent, system);
        var swatches = Enum.GetValues<AccentColor>().ToDictionary(a => a, a => Palette.Get(dark, a, system).Accent);

        // 先加新的再拿掉舊的，中間才不會閃過 Fluent 原本的顏色。
        // 舊的從視窗裡找，不記在欄位：程式可能在建立 LookManager 之後才載入 XAML，把整個 Resources 換掉
        var dictionaries = window.Resources.MergedDictionaries;
        dictionaries.Add(new LookResources(Colors, Palette.Problem(dark), swatches));

        // 加的時候會通知顏色變了，程式可能在裡面又換一次外觀，所以可能不只一份。最後面的是最新的
        foreach (var old in dictionaries.OfType<LookResources>().SkipLast(1).ToList())
            dictionaries.Remove(old);
    }

    // Windows 換主題色時，選「跟著 Windows」的整個重畫。沒選的也要重畫，挑主題色的「跟著 Windows」色塊會跟著變
    private void OnColorValuesChanged(object? sender, PlatformColorValues e)
    {
        if (_window is { } window)
            ShowColors(window);
    }

    // 測試用的 headless 平台和非 Windows 的平台可能給全透明的預設值，當成拿不到
    internal static Color? SystemAccent() =>
        Application.Current?.PlatformSettings?.GetColorValues().AccentColor1 is { A: 255 } color ? color : null;

    private void OnThemeVariantChanged(object? sender, EventArgs e)
    {
        if (_window is { } window)
            ShowColors(window);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_window is { } window)
        {
            window.ActualThemeVariantChanged -= OnThemeVariantChanged;
            if (Application.Current?.PlatformSettings is { } platform)
                platform.ColorValuesChanged -= OnColorValuesChanged;
            window.Closed -= OnClosed;
            _window = null;
        }
    }
}
