using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Architecture.Tests;

/// <summary>編譯套件的那台電腦上，不能出現在套件裡的文字。</summary>
/// <param name="Account">帳號名稱。</param>
/// <param name="Homes">家目錄，包含 Windows 短檔名的寫法。</param>
/// <param name="Repos">repo 的資料夾，包含 Windows 短檔名的寫法。</param>
/// <param name="HasSharedAccount">帳號是大家共用的，看不出是誰，不用找。</param>
internal sealed record BuildMachine(string Account, IReadOnlyList<string> Homes, IReadOnlyList<string> Repos, bool HasSharedAccount = false)
{
    public static BuildMachine ThisOne(string repo) =>
        new(Environment.UserName, WithShortForms(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), WithShortForms(repo),
            IsSharedAccount(Environment.UserName, Environment.GetEnvironmentVariable("GITHUB_ACTIONS")));

    // GitHub Actions 的 macOS 帳號都叫 runner，DeskKit 的類別名稱裡就有這個字，找的話一定會誤報
    internal static bool IsSharedAccount(string account, string? gitHubActions) => account == "runner" && gitHubActions == "true";

    // Windows 的短檔名像 C:\PROGRA~1。%TEMP% 這種路徑是前半段短、後半段一般，所以從每一層切開各換一次
    private static List<string> WithShortForms(string path)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        var forms = new List<string> { path };
        if (OperatingSystem.IsWindows())
        {
            for (var folder = path; folder is not null; folder = Path.GetDirectoryName(folder))
                forms.Add(ShortForm(folder) + path[folder.Length..]);
        }

        return [.. forms.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    [SupportedOSPlatform("windows")]
    private static string ShortForm(string path)
    {
        var buffer = new char[1024];
        var length = GetShortPathName(path, buffer, buffer.Length);
        return length > 0 && length < buffer.Length ? new string(buffer, 0, length) : throw new Win32Exception();
    }

    [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetShortPathName(string path, [Out] char[] buffer, int size);
}
