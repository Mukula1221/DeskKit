using DeskKit.Core.Toasts;

namespace DeskKit.UI.Tests.ReadmeExamples;

/// <summary>
/// src/DeskKit.UI/README.md 的範例。兩邊要一樣，由 Architecture.Tests 的 ReadmeTests 檢查。
/// </summary>
internal static class ToastButtonsExample
{
    private const string ToastId = "low-space";

    public static void Example(IToastService toasts, string text)
    {
        #region README
        toasts.ButtonClicked += (id, button) =>
        {
            if (id == ToastId && button == "later")
                RemindAgainIn(TimeSpan.FromHours(1));
        };
        toasts.Show(new Toast(ToastId, "磁碟空間不多了", text) { Buttons = [new("later", "1 小時後再提醒")] });
        #endregion
    }

    private static void RemindAgainIn(TimeSpan delay)
    {
    }
}
