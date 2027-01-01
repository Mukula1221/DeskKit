using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace DeskKit.UI.Forms;

/// <summary>
/// 畫出一份設定表單。<c>DataContext</c> 放 <see cref="FormModel"/>，換成另一個就會重新畫。
/// </summary>
/// <remarks>
/// <para>
/// 外觀要先照 <see cref="Look.LookManager"/> 的說明設定好。表單不會自己捲動，也沒有儲存按鈕，
/// 通常和按鈕一起放進 <see cref="ScrollViewer"/>。寬度 400 以上都放得下。
/// </para>
/// <para>
/// 從畫面上拿掉、視窗關閉，或 <c>DataContext</c> 換掉的時候，會取消正在載入的清單和正在等的登入。只能在畫面執行緒（UI thread）上使用。
/// </para>
/// <para>
/// 這些時候不會清掉輸入過的密碼，因為表單可能只是暫時拿掉。存好或放棄修改之後，要自己呼叫 <see cref="FormModel.ForgetTypedSecrets"/>。
/// </para>
/// <para>
/// 不要把 Avalonia 的 <c>LogToTrace</c> 開到 <c>Verbose</c> 再存下來。Avalonia 在這個等級會記下每個屬性的值，
/// 包含密碼輸入框裡的文字，所有的 Avalonia 程式都一樣。預設的等級是 <c>Warning</c>，不會記。
/// </para>
/// </remarks>
public partial class FormView : UserControl
{
    private FormModel? _shown;

    /// <summary>建立還沒有內容的表單。</summary>
    public FormView() => InitializeComponent();

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_shown == DataContext)
            return;
        _shown?.CancelLoading();
        _shown = DataContext as FormModel;
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _shown?.CancelLoading();
    }

    private async void OnLoadClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ChoicesFieldModel field } button)
            return;

        // 載入中按鈕不能按，Avalonia 會讓它失去焦點。不還給它的話，用鍵盤的人要從視窗最前面重新走一次
        var method = button.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Unspecified;
        await field.LoadAsync();
        if (TopLevel.GetTopLevel(button)?.FocusManager is { } focus && focus.GetFocusedElement() is null)
            button.Focus(method);
    }

    // 登入中按鈕換成「取消」，登入完再換回來，焦點要跟著換
    private async void OnSignInClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SignInFieldModel field, Parent: Panel panel } button)
            return;

        var method = button.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Unspecified;
        var cancel = panel.Children.OfType<Button>().Last();
        var signingIn = field.SignInAsync();
        if (field.IsSigningIn)
            cancel.Focus(method);
        await signingIn;
        if (TopLevel.GetTopLevel(button)?.FocusManager is { } focus && (focus.GetFocusedElement() is null || focus.GetFocusedElement() == cancel))
            button.Focus(method);
    }

    private void OnCancelSignInClick(object? sender, RoutedEventArgs e) => ((sender as Control)?.DataContext as SignInFieldModel)?.CancelSignIn();
}
