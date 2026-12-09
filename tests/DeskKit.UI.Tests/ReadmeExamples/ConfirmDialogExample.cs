using Avalonia.Controls;
using DeskKit.Core.Look;
using DeskKit.UI;

namespace MyApp;

internal sealed class TrashPage(Window owner, Appearance look)
{
    public async Task DeleteForeverAsync(string title)
    {
        var question = new ConfirmViewModel($"要永久刪除「{title}」嗎？", "刪除後找不回來。", "刪除");
        if (await new ConfirmDialog(question, look).ShowDialog<bool>(owner)) Delete(title);
    }

    private static void Delete(string title)
    {
    }
}
