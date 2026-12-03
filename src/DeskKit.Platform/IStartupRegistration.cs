namespace DeskKit.Platform;

/// <summary>使用者登入電腦時，要不要自動啟動這個程式。</summary>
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
