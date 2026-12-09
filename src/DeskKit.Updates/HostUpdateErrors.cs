using DeskKit.Core.Storage;
using DeskKit.Core.Updates;

namespace DeskKit.Updates;

/// <summary>把檢查、下載或準備主程式新版時的錯誤換成給使用者看的原因，接在「檢查更新失敗：」「更新沒有完成：」這些字後面。</summary>
public static class HostUpdateErrors
{
    /// <summary>主程式的更新檔大小或 SHA-256 不對，或 Velopack 說雜湊不對。</summary>
    public const string Tampered = "下載的更新檔不完整或被改過，沒有使用";

    /// <summary>主程式索引的格式比較新。整句單獨顯示，不接在「檢查更新失敗：」後面。</summary>
    public const string NewerFormat = "這一版沒辦法自動更新，請到 GitHub 下載新版";

    /// <summary>給使用者看的原因。</summary>
    /// <param name="error">檢查、下載或準備時丟的例外。</param>
    /// <exception cref="ArgumentNullException"><paramref name="error"/> 是 null。</exception>
    public static string Reason(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);

        return error switch
        {
            DownloadException download => DownloadErrors.Reason(download, "GitHub 上找不到主程式的更新資料", Tampered),
            HostInstallException { Failure: HostInstallFailure.Tampered } => Tampered,
            HostInstallException => "更新檔準備不起來，詳細內容在 log",
            HostIndexException { Problem: IndexProblem.NewerFormat } => NewerFormat,
            HostIndexException => "下載的資料沒有正確的簽章，沒有使用",
            IOException or UnauthorizedAccessException => WriteErrors.Reason(error, "資料夾") ?? "更新檔存不進去，詳細內容在 log",
            _ => "發生沒有預期的錯誤，詳細內容在 log",
        };
    }
}
