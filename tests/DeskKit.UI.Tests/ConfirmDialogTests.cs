using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DeskKit.Core.Look;

namespace DeskKit.UI.Tests;

public sealed class ConfirmDialogTests
{
    private static readonly ConfirmViewModel Question = new("要永久刪除這則通知嗎？", "刪除後找不回來。", "刪除");

    [Fact]
    public Task ShowsTheQuestion() => HeadlessApp.RunAsync(async () =>
    {
        var (owner, dialog, answer) = Open();

        var texts = dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("要永久刪除這則通知嗎？", texts);
        Assert.Contains("刪除後找不回來。", texts);
        Assert.Equal("刪除", dialog.Title);
        Assert.Equal(["刪除", "取消"], Buttons(dialog).Select(b => b.Content as string));

        dialog.Close();
        Assert.False(await answer);
        owner.Close();
    });

    [Fact]
    public Task Confirm_ReturnsTrue() => HeadlessApp.RunAsync(async () =>
    {
        var (owner, dialog, answer) = Open();

        Buttons(dialog)[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.True(await answer);
        owner.Close();
    });

    [Fact]
    public Task Cancel_ReturnsFalse() => HeadlessApp.RunAsync(async () =>
    {
        var (owner, dialog, answer) = Open();

        Buttons(dialog)[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.False(await answer);
        owner.Close();
    });

    [Fact]
    public Task Escape_ReturnsFalse() => HeadlessApp.RunAsync(async () =>
    {
        var (owner, dialog, answer) = Open();

        dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);

        Assert.False(await answer);
        owner.Close();
    });

    // 刪掉的東西救不回來，按 Enter 不能就這樣刪
    [Fact]
    public Task Enter_DoesNotConfirm() => HeadlessApp.RunAsync(async () =>
    {
        var (owner, dialog, answer) = Open();
        var buttons = Buttons(dialog);
        Assert.False(buttons[0].IsDefault);
        Assert.True(buttons[1].IsCancel);

        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        Assert.False(answer.IsCompleted);
        dialog.Close();
        Assert.False(await answer);
        owner.Close();
    });

    // 按鈕靠右、一樣寬，主要按鈕在左
    [Fact]
    public Task Buttons_AreTheSameWidth_OnTheRight() => HeadlessApp.RunAsync(async () =>
    {
        var (owner, dialog, answer) = Open();
        dialog.UpdateLayout();
        var buttons = Buttons(dialog);

        Assert.Equal(buttons[0].Bounds.Width, buttons[1].Bounds.Width);
        var (confirm, cancel) = (buttons[0].TranslatePoint(default, dialog)!.Value, buttons[1].TranslatePoint(default, dialog)!.Value);
        Assert.True(confirm.X < cancel.X);
        Assert.True(cancel.X + buttons[1].Bounds.Width > dialog.Bounds.Width - 40);

        dialog.Close();
        await answer;
        owner.Close();
    });

    [Fact]
    public void ViewModel_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => new ConfirmViewModel(null!, "", ""));
        Assert.Throws<ArgumentNullException>(() => new ConfirmViewModel("", null!, ""));
        Assert.Throws<ArgumentNullException>(() => new ConfirmViewModel("", "", null!));
    }

    private static (Window Owner, ConfirmDialog Dialog, Task<bool> Answer) Open()
    {
        var owner = new Window();
        owner.Show();
        var dialog = new ConfirmDialog(Question, Appearance.Default);
        var answer = dialog.ShowDialog<bool>(owner);
        return (owner, dialog, answer);
    }

    private static List<Button> Buttons(Window dialog) => [.. dialog.GetVisualDescendants().OfType<Button>()];
}
