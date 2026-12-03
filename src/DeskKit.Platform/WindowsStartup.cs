using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace DeskKit.Platform;

/// <summary>
/// 讓程式在使用者登入 Windows 時自動啟動。只影響目前的 Windows 帳號，不需要系統管理員權限。
/// </summary>
/// <remarks>
/// <para>
/// 設定寫在 registry 的 <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>，名稱是 appName。
/// 使用者也可以在工作管理員的「啟動應用程式」停用，Windows 會另外記下來，這裡兩邊都會看。
/// </para>
/// <para>
/// 可以從多個執行緒呼叫。同時呼叫 <see cref="Set"/> 要求不同的結果時，最後是哪一個不一定。
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsStartup : IStartupRegistration
{
    private const string WindowsRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string WindowsApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    // 微軟文件寫的上限
    private const int MaxCommandLength = 260;

    private readonly string _appName;
    private readonly string _command;
    private readonly string _runKey;
    private readonly string _approvedKey;

    /// <summary>準備好這個程式的開機啟動，還不會改任何設定。</summary>
    /// <param name="appName">程式的名稱，要和別的程式不一樣。會出現在 registry，Windows 不分大小寫。</param>
    /// <param name="executablePath">
    /// 要啟動的程式，一定要是完整路徑。只給檔名的話，Windows 會自己到別的資料夾找，可能啟動別人放的程式。
    /// </param>
    /// <param name="arguments">啟動時給程式的參數，會原封不動接在路徑後面，有空白的參數要自己加引號。沒有就給空字串。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="appName"/> 是空字串。<paramref name="executablePath"/> 不是完整路徑，或含有雙引號。或任何參數含有 NUL 字元。
    /// </exception>
    /// <exception cref="PlatformNotSupportedException">作業系統不是 Windows。</exception>
    public WindowsStartup(string appName, string executablePath, string arguments)
        : this(appName, executablePath, arguments, WindowsRunKey, WindowsApprovedKey)
    {
    }

    // 測試不能動到使用者真正的開機啟動，所以位置可以換
    internal WindowsStartup(string appName, string executablePath, string arguments, string runKey, string approvedKey)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("WindowsStartup 只能在 Windows 使用。");
        ArgumentException.ThrowIfNullOrEmpty(appName);
        ArgumentNullException.ThrowIfNull(executablePath);
        ArgumentNullException.ThrowIfNull(arguments);
        ThrowIfCutOff(appName, nameof(appName));
        ThrowIfCutOff(executablePath, nameof(executablePath));
        ThrowIfCutOff(arguments, nameof(arguments));
        if (executablePath.Contains('"'))
            throw new ArgumentException("路徑不能有雙引號，會自動加上。", nameof(executablePath));
        if (!Path.IsPathFullyQualified(executablePath))
            throw new ArgumentException($"「{executablePath}」不是完整路徑，Windows 可能會啟動別的程式。", nameof(executablePath));

        _appName = appName;
        // 沒有引號的話，C:\Program Files\a.exe 會先被當成 C:\Program.exe
        _command = arguments.Length == 0 ? $"\"{executablePath}\"" : $"\"{executablePath}\" {arguments}";
        _runKey = runKey;
        _approvedKey = approvedKey;
    }

    /// <summary>
    /// 登入時會不會自動啟動：已經設定，而且使用者沒有在工作管理員停用。每次都重新讀取 registry。
    /// 只看有沒有設定，不看設定的路徑對不對。程式可能換過位置的話，呼叫 <see cref="Set"/> 寫入目前的路徑。
    /// </summary>
    /// <exception cref="SecurityException">沒有權限讀取 registry。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限讀取 registry。</exception>
    /// <exception cref="IOException">讀取 registry 失敗。</exception>
    public bool IsEnabled
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(_runKey);
            if (run?.GetValue(_appName) is null) return false;

            // 工作管理員停用時不會刪掉 Run 的設定，而是在這裡寫一個值，第一個 byte 是奇數
            using var approved = Registry.CurrentUser.OpenSubKey(_approvedKey);
            return approved?.GetValue(_appName) is not byte[] { Length: > 0 } state || state[0] % 2 == 0;
        }
    }

    /// <summary>
    /// 開啟或關閉自動啟動。開啟時一定會寫入目前的路徑和參數，使用者在工作管理員停用過的話也會解除。
    /// 關閉時兩邊的設定都會刪掉。
    /// </summary>
    /// <param name="isEnabled">true 是開啟，false 是關閉。</param>
    /// <exception cref="InvalidOperationException">
    /// 要開啟，但是路徑加上引號和參數超過 260 個字元。微軟文件寫的上限就是 260，超過的話 Windows 可能不會啟動，所以什麼都不寫。
    /// </exception>
    /// <exception cref="SecurityException">沒有權限修改 registry。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限修改 registry，例如被公司的原則鎖住。</exception>
    /// <exception cref="IOException">修改 registry 失敗。</exception>
    public void Set(bool isEnabled)
    {
        if (!isEnabled)
        {
            Remove(_runKey);
            Remove(_approvedKey);
            return;
        }

        if (_command.Length > MaxCommandLength)
        {
            throw new InvalidOperationException(
                $"開機啟動的指令有 {_command.Length} 個字元，Windows 最多只能有 {MaxCommandLength} 個。把程式放到比較短的路徑，或減少參數。");
        }

        using (var run = Registry.CurrentUser.CreateSubKey(_runKey))
        {
            run.SetValue(_appName, _command, RegistryValueKind.String);
        }

        Remove(_approvedKey);
    }

    private void Remove(string keyPath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(_appName, throwOnMissingValue: false);
    }

    // registry 把 NUL 當作結尾，後面的內容會不見
    private static void ThrowIfCutOff(string value, string paramName)
    {
        if (value.Contains('\0')) throw new ArgumentException($"{paramName} 不能有 NUL 字元。", paramName);
    }
}
