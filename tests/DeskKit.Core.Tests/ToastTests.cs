using DeskKit.Core.Toasts;

namespace DeskKit.Core.Tests;

public sealed class ToastTests
{
    [Fact]
    public void Buttons_AreCopied_AndCompared()
    {
        List<ToastButton> buttons = [new("open", "打開"), new("read", "已讀")];
        var toast = new Toast("a", "標題", "內文") { Buttons = buttons };
        buttons.Clear();

        Assert.Equal(2, toast.Buttons.Count);
        Assert.True(toast.Buttons is ICollection<ToastButton> { IsReadOnly: true });

        // 清單是不同的物件，內容一樣就要相等，不然測試和比對都會失準
        var same = new Toast("a", "標題", "內文") { Buttons = [new("open", "打開"), new("read", "已讀")] };
        Assert.Equal(same, toast);
        Assert.Equal(same.GetHashCode(), toast.GetHashCode());
        Assert.NotEqual(same with { Buttons = [new("read", "已讀"), new("open", "打開")] }, toast);
        Assert.NotEqual(same with { Buttons = [] }, toast);
        Assert.NotEqual(same with { Body = "別的" }, toast);
        Assert.Equal(new Toast("a", "標題", "內文"), new Toast("a", "標題", "內文") { Buttons = [] });

        Assert.Throws<ArgumentNullException>(() => new Toast("a", "標題", "內文") { Buttons = null! });
    }
}
