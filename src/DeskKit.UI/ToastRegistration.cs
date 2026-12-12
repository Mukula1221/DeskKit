using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace DeskKit.UI;

/// <summary>
/// 解除系統通知的登記，例如解除安裝程式時。只影響目前的 Windows 帳號，不需要系統管理員權限。
/// </summary>
/// <remarks>
/// <para>
/// 程式打開系統通知時（<c>WithAppNotifications</c>），通知套件會在 registry 登記兩樣東西：
/// <c>HKCU\Software\Classes\AppUserModelId\{名稱}</c> 讓 Windows 認得這支程式，
/// 它的 <c>CustomActivator</c> 指到 <c>HKCU\Software\Classes\CLSID\{…}</c>，記著點了通知要啟動哪個程式（<c>LocalServer32</c>）。
/// 程式刪掉之後這兩樣還留著，點舊的通知會試著啟動一個不存在的程式。這裡兩樣一起刪。
/// </para>
/// <para>Windows「通知」設定裡這支程式的開關是使用者自己的選擇，不會刪。</para>
/// </remarks>
[SupportedOSPlatform("windows")]
public static class ToastRegistration
{
    private const string ClassesKey = @"Software\Classes";

    /// <summary>刪掉 <paramref name="appUserModelId"/> 的登記，和它指到的 CLSID。</summary>
    /// <param name="appUserModelId">打開系統通知時給的 <c>AppUserModelId</c>。</param>
    /// <param name="onlyIf">
    /// 收點了通知會啟動的程式路徑，回傳 true 才刪，false 的話兩樣都留著。
    /// 同一個名稱可能有別的地方的同一支程式在用，例如另一份免安裝的，可以用路徑判斷是不是自己的。
    /// 路徑有引號的話會拿掉引號和後面的參數。沒有 CLSID、或讀不到路徑時收到 null。不給的話一律刪。
    /// </param>
    /// <returns>刪掉了。沒有這個名稱的登記，或 <paramref name="onlyIf"/> 回傳 false 時是 false。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="appUserModelId"/> 是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="appUserModelId"/> 是空字串或有反斜線。</exception>
    /// <exception cref="PlatformNotSupportedException">作業系統不是 Windows。</exception>
    /// <exception cref="SecurityException">沒有權限讀取或修改 registry。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限修改 registry。</exception>
    /// <exception cref="IOException">讀取或修改 registry 失敗。</exception>
    public static bool Remove(string appUserModelId, Func<string?, bool>? onlyIf = null) => Remove(appUserModelId, onlyIf, ClassesKey);

    /// <summary>
    /// 和 <see cref="Remove(string, Func{string?, bool}?)"/> 一樣，但是到 <c>HKCU</c> 底下的 <paramref name="classesKey"/> 找登記。
    /// 給程式自己的測試用，測試不能動到真正的登記。
    /// </summary>
    /// <param name="appUserModelId">打開系統通知時給的 <c>AppUserModelId</c>。</param>
    /// <param name="onlyIf">同 <see cref="Remove(string, Func{string?, bool}?)"/>。</param>
    /// <param name="classesKey"><c>HKCU</c> 底下的位置，裡面有 <c>AppUserModelId</c> 和 <c>CLSID</c> 兩個機碼，例如 <c>Software\MyAppTests</c>。</param>
    /// <returns>刪掉了。</returns>
    /// <exception cref="ArgumentNullException">任何字串參數是 null。</exception>
    /// <exception cref="ArgumentException">字串參數是空字串，或 <paramref name="appUserModelId"/> 有反斜線。</exception>
    /// <exception cref="PlatformNotSupportedException">作業系統不是 Windows。</exception>
    /// <exception cref="SecurityException">沒有權限讀取或修改 registry。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限修改 registry。</exception>
    /// <exception cref="IOException">讀取或修改 registry 失敗。</exception>
    public static bool Remove(string appUserModelId, Func<string?, bool>? onlyIf, string classesKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(appUserModelId);
        ArgumentException.ThrowIfNullOrEmpty(classesKey);

        // 名稱是 registry 路徑的一段，有反斜線的話會刪到別的機碼
        if (appUserModelId.Contains('\\'))
            throw new ArgumentException("AppUserModelId 不能有反斜線。", nameof(appUserModelId));
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("ToastRegistration 只能在 Windows 使用。");

        var nameKey = $@"{classesKey}\AppUserModelId\{appUserModelId}";
        string? activator;
        using (var key = Registry.CurrentUser.OpenSubKey(nameKey))
        {
            if (key is null) return false;
            activator = key.GetValue("CustomActivator") as string;
        }

        var serverKey = Guid.TryParse(activator, out var clsid) ? $@"{classesKey}\CLSID\{clsid:B}" : null;
        if (onlyIf is not null && !onlyIf(serverKey is null ? null : ProgramOf(serverKey))) return false;

        if (serverKey is not null) Registry.CurrentUser.DeleteSubKeyTree(serverKey, throwOnMissingSubKey: false);
        Registry.CurrentUser.DeleteSubKeyTree(nameKey, throwOnMissingSubKey: false);
        return true;
    }

    // LocalServer32 的預設值是啟動的指令。通知套件登記時沒有加引號，有引號的是別的程式自己寫的
    private static string? ProgramOf(string serverKey)
    {
        using var local = Registry.CurrentUser.OpenSubKey($@"{serverKey}\LocalServer32");
        if (local?.GetValue(null) is not string { Length: > 0 } command) return null;

        command = command.Trim();
        if (!command.StartsWith('"')) return command;
        var end = command.IndexOf('"', 1);
        return end < 0 ? command[1..] : command[1..end];
    }
}
