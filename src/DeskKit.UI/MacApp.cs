using System.Runtime.Versioning;
using Avalonia.Threading;
using DeskKit.UI.Mac;

namespace DeskKit.UI;

/// <summary>常駐在 macOS 選單列的程式要調整的事。</summary>
[SupportedOSPlatform("macos")]
public static class MacApp
{
    // NSActivityUserInitiatedAllowingIdleSystemSleep：不放慢這支程式，但是電腦照樣可以睡眠
    private const nint KeepRunningButLetTheMacSleep = 0x00EFFFFF;

    // NSApplicationActivationPolicy
    private const nint Regular = 0;
    private const nint Accessory = 1;

    /// <summary>使用者有沒有在「系統設定 → 輔助使用 → 顯示」打開「減少動態效果」。打開的話，畫面不要有動畫。</summary>
    public static bool ReducesMotion =>
        ObjC.IsTrue(ObjC.Send(ObjC.Send(ObjC.Class("NSWorkspace"), "sharedWorkspace"), "accessibilityDisplayShouldReduceMotion"));

    /// <summary>
    /// 程式要不要出現在 Dock 和 ⌘Tab。常駐的程式只在視窗打開時出現，關掉視窗後只留選單列的圖示。
    /// 沒有出現時，畫面最上方也不會有程式的選單。
    /// </summary>
    /// <remarks>一開始就不要出現的話，<c>Info.plist</c> 的 <c>LSUIElement</c> 要設成 true，不然啟動時會在 Dock 閃一下。</remarks>
    /// <param name="shown">要出現是 true。</param>
    /// <exception cref="InvalidOperationException">不是在畫面執行緒上呼叫。</exception>
    public static void ShowInDock(bool shown)
    {
        Dispatcher.UIThread.VerifyAccess();
        ObjC.Send(ObjC.Send(ObjC.Class("NSApplication"), "sharedApplication"), "setActivationPolicy:", shown ? Regular : Accessory);
    }

    /// <summary>
    /// 不讓 macOS 在程式沒有視窗時把計時器放慢（App Nap），定時查詢和斷線重連才會準時。電腦照樣可以睡眠。
    /// 啟動時呼叫一次，到程式結束都有效。
    /// </summary>
    /// <param name="reason">為什麼需要，給看系統紀錄的人看。</param>
    /// <exception cref="ArgumentException"><paramref name="reason"/> 是 null 或空的。</exception>
    public static void KeepTimersOnTime(string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);

        using var temporary = ObjC.TemporaryObjects();
        var text = ObjC.Text(reason);
        var process = ObjC.Send(ObjC.Class("NSProcessInfo"), "processInfo");

        // 放開就失效了，所以多留一次，不放開
        ObjC.Send(ObjC.Send(process, "beginActivityWithOptions:reason:", KeepRunningButLetTheMacSleep, text), "retain");
        ObjC.Release(text);
    }
}
