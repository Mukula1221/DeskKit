using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using DeskKit.Core.Look;

namespace DeskKit.UI.Look;

/// <summary>
/// 讓常駐圖示的右鍵選單跟著程式的外觀。
/// </summary>
/// <remarks>
/// <para>
/// Avalonia 在 Windows 上把 <c>TrayIcon.Menu</c> 畫成一個自己開的小視窗，內容是 <see cref="MenuFlyoutPresenter"/>。
/// 這個小視窗沒有 <see cref="LookManager"/>，所以是 Fluent 原本的顏色，明暗也跟著 Windows，不跟著程式。
/// </para>
/// <para>
/// <see cref="Follow"/> 之後，每次有「還沒有 DeskKit 外觀、內容是 <see cref="MenuFlyoutPresenter"/>」的視窗打開，就替它套上外觀。
/// 這是照 Avalonia 12.2.1 的做法判斷的，換 Avalonia 版本時要再確認常駐圖示的選單還是這樣畫。
/// </para>
/// </remarks>
public static class TrayMenuLook
{
    /// <summary>開始讓常駐圖示的選單跟著外觀。只能在畫面執行緒上呼叫。</summary>
    /// <param name="appearance">選單打開時呼叫，回傳現在的外觀。</param>
    /// <returns>Dispose 之後不再處理新打開的選單。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="appearance"/> 是 null。</exception>
    public static IDisposable Follow(Func<Appearance> appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);

        return Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            if (window.Classes.Contains("deskkit") || window.Content is not MenuFlyoutPresenter) return;

            // LookManager 在視窗關閉時自己放開，不用留著
            new LookManager(window).Apply(appearance());
        }, RoutingStrategies.Direct);
    }

    /// <summary>
    /// 選單用這個外觀打開時的顏色，給程式畫選單項目的圖示。<see cref="ColorMode.System"/> 看程式現在的明暗，
    /// 「跟著 Windows」用 Windows 現在的主題色。只能在畫面執行緒上呼叫。
    /// </summary>
    /// <param name="appearance">選單的外觀。</param>
    /// <exception cref="ArgumentNullException"><paramref name="appearance"/> 是 null。</exception>
    public static PaletteColors ColorsFor(Appearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);

        var dark = appearance.Mode switch
        {
            ColorMode.Dark => true,
            ColorMode.Light => false,
            _ => LookManager.IsDark(Application.Current?.ActualThemeVariant),
        };
        return Palette.Get(dark, appearance.Accent, LookManager.SystemAccent());
    }
}
