using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DeskKit.Platform;

/// <summary>
/// 在 macOS 登入時自動啟動：在 <c>~/Library/LaunchAgents</c> 放一個設定檔，下次登入時由系統啟動程式。
/// 不需要系統管理員權限，只影響目前的使用者。
/// </summary>
/// <remarks>
/// 使用者也可以在「系統設定 → 一般 → 登入項目」關掉，那裡關掉之後設定檔還在，所以 <see cref="IsEnabled"/> 還是 true。
/// </remarks>
[SupportedOSPlatform("macos")]
public sealed partial class MacStartup : IStartupRegistration
{
    private readonly string _path;
    private readonly string _content;

    /// <summary>建立時不會改任何設定。</summary>
    /// <param name="label">這個啟動項目的名稱，每個程式要不一樣，例如 <c>com.example.myapp</c>。只能有英文字母、數字、<c>.</c> 和 <c>-</c>。</param>
    /// <param name="executablePath">程式的完整路徑。包成 .app 的話，是裡面 <c>Contents/MacOS</c> 的那一個。</param>
    /// <param name="arguments">啟動時的參數，一項一個，不用加引號。</param>
    /// <param name="bundleId">.app 的 bundle identifier。有寫的話，系統設定的登入項目會顯示程式的名稱和圖示。</param>
    /// <exception cref="PlatformNotSupportedException">作業系統不是 macOS。</exception>
    /// <exception cref="ArgumentNullException"><paramref name="label"/>、<paramref name="executablePath"/>、<paramref name="arguments"/> 是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="label"/> 有不能用的字，或 <paramref name="executablePath"/> 不是完整路徑。</exception>
    public MacStartup(string label, string executablePath, IReadOnlyList<string> arguments, string? bundleId = null)
        : this(label, executablePath, arguments, bundleId, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents"))
    {
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("MacStartup 只能在 macOS 使用。");
    }

    // 測試不能動到使用者真正的登入項目，所以資料夾可以換。只有讀寫檔案，哪個系統都能測
    internal MacStartup(string label, string executablePath, IReadOnlyList<string> arguments, string? bundleId, string folder)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(executablePath);
        ArgumentNullException.ThrowIfNull(arguments);
        if (!Label().IsMatch(label)) throw new ArgumentException($"「{label}」只能有英文字母、數字、. 和 -，不能用 . 開頭。", nameof(label));
        if (!Path.IsPathFullyQualified(executablePath)) throw new ArgumentException($"「{executablePath}」不是完整路徑。", nameof(executablePath));

        _path = Path.Combine(folder, label + ".plist");
        _content = Content(label, [executablePath, .. arguments], bundleId);
    }

    /// <inheritdoc/>
    public bool IsEnabled => File.Exists(_path);

    /// <inheritdoc/>
    public void Set(bool isEnabled)
    {
        if (!isEnabled)
        {
            if (File.Exists(_path)) File.Delete(_path);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        // 寫到一半當掉的話，系統會讀到壞掉的設定，所以寫好再換上去
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, _content);
        File.Move(temporary, _path, overwrite: true);
    }

    private static string Content(string label, IReadOnlyList<string> command, string? bundleId)
    {
        var settings = new List<XElement>
        {
            new("key", "Label"), new("string", label),
            new("key", "ProgramArguments"), new("array", command.Select(part => new XElement("string", part))),
            new("key", "RunAtLoad"), new("true"),

            // 只在有畫面的登入啟動，用 ssh 登入時不會
            new("key", "LimitLoadToSessionType"), new("string", "Aqua"),
            new("key", "ProcessType"), new("string", "Interactive"),

            // 程式結束時，它開的程式照樣執行。不設的話 macOS 會一起關掉，重新啟動和換上新版都會停在一半
            new("key", "AbandonProcessGroup"), new("true"),
        };
        if (bundleId is not null) settings.AddRange([new("key", "AssociatedBundleIdentifiers"), new("string", bundleId)]);

        var document = new XDocument(
            new XDocumentType("plist", "-//Apple//DTD PLIST 1.0//EN", "http://www.apple.com/DTDs/PropertyList-1.0.dtd", null),
            new XElement("plist", new XAttribute("version", "1.0"), new XElement("dict", settings)));
        return $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n{document}\n";
    }

    [GeneratedRegex(@"^[A-Za-z0-9-][A-Za-z0-9.-]{0,199}\z")]
    private static partial Regex Label();
}
