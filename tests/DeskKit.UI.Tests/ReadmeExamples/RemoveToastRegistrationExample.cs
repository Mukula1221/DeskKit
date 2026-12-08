using DeskKit.UI;

namespace DeskKit.UI.Tests.ReadmeExamples;

/// <summary>
/// src/DeskKit.UI/README.md 的範例。兩邊要一樣，由 Architecture.Tests 的 ReadmeTests 檢查。
/// 只編譯，不執行，因為會用固定的名稱動到使用者真正的通知登記。
/// </summary>
internal static class RemoveToastRegistrationExample
{
    public static void Example(string installFolder)
    {
        #region README
        if (!OperatingSystem.IsWindows())
            return;

        // 結尾補上 \，不然 C:\Apps\MyApp 會把 C:\Apps\MyApp2 裡的程式也當成自己的
        var folder = Path.TrimEndingDirectorySeparator(installFolder) + Path.DirectorySeparatorChar;

        // 同一台電腦上另一份可攜版登記的通知，路徑不在安裝資料夾裡，會留著
        ToastRegistration.Remove("DeskKit.Sample",
            program => program is not null && program.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
        #endregion
    }
}
