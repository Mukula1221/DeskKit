namespace DeskKit.Platform;

/// <summary>使用者登入電腦時，要不要自動啟動這個程式。實作要能從多個執行緒呼叫。</summary>
/// <remarks>
/// 設定存在作業系統裡，所以讀和寫都可能失敗，例如沒有權限。丟哪些例外由實作決定，要寫在實作的說明。
/// Windows 的看 <see cref="WindowsStartup"/>。只認得這個介面的程式，要準備好接住例外並告訴使用者，不能假設一定成功。
/// </remarks>
public interface IStartupRegistration
{
    /// <summary>
    /// 目前會不會自動啟動。每次都重新讀取，因為使用者可以在程式外面改，例如 Windows 的工作管理員。
    /// </summary>
    bool IsEnabled { get; }

    /// <summary>開啟或關閉自動啟動。已經是要的狀態時也可以呼叫。</summary>
    /// <param name="isEnabled">true 是開啟，false 是關閉。</param>
    void Set(bool isEnabled);
}
