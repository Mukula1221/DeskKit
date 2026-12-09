using System.Text.RegularExpressions;

namespace DeskKit.Core.Storage;

/// <summary>檔名的檢查。</summary>
public static partial class FileNames
{
    /// <summary>
    /// Windows 把這些名稱當成裝置，例如 <c>CON</c>、<c>nul.txt</c>、<c>COM1.log</c>。
    /// 不管副檔名是什麼，寫進去的資料不會變成檔案。
    /// </summary>
    /// <param name="name">檔名，不含路徑。</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> 是 null。</exception>
    public static bool IsDeviceName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return DeviceName().IsMatch(name.Split('.')[0].TrimEnd(' '));
    }

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeviceName();
}
