using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DeskKit.UI.Forms;

/// <summary>
/// 畫出一份設定表單。<c>DataContext</c> 放 <see cref="FormModel"/>，換成另一個就會重新畫。
/// </summary>
/// <remarks>
/// <para>
/// 外觀要先照 <see cref="Look.LookManager"/> 的說明設定好。表單不會自己捲動，也沒有儲存按鈕，
/// 通常和按鈕一起放進 <see cref="ScrollViewer"/>。一個欄位一列，名稱在左、控制項在右，窄的時候控制項換到名稱下面。寬度 260 以上都放得下。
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
    /// <summary><see cref="Footer"/> 的屬性。</summary>
    public static readonly StyledProperty<object?> FooterProperty = AvaloniaProperty.Register<FormView, object?>(nameof(Footer));

    /// <summary><see cref="FooterTemplate"/> 的屬性。</summary>
    public static readonly StyledProperty<IDataTemplate?> FooterTemplateProperty = AvaloniaProperty.Register<FormView, IDataTemplate?>(nameof(FooterTemplate));

    private FormModel? _shown;

    /// <summary>建立還沒有內容的表單。</summary>
    public FormView() => InitializeComponent();

    /// <summary>放在第一張卡片最下面的東西，例如「測試連線」按鈕要用的資料。null 就沒有那一列。</summary>
    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    /// <summary><see cref="Footer"/> 怎麼畫。換一份表單時會重新畫一次。</summary>
    public IDataTemplate? FooterTemplate
    {
        get => GetValue(FooterTemplateProperty);
        set => SetValue(FooterTemplateProperty, value);
    }

    /// <summary>
    /// 把焦點移到第一個有問題的欄位，捲到看得到的地方。表單比視窗長的時候，呼叫 <see cref="FormModel.ShowProblems"/> 之後接著呼叫，使用者才知道為什麼沒有存。
    /// 問題不屬於看得到的欄位時捲到表單最上面，焦點不動。沒有問題就不做事。
    /// </summary>
    /// <param name="method">使用者是用鍵盤還是滑鼠，決定要不要畫焦點的外框。</param>
    public void GoToFirstProblem(NavigationMethod method = NavigationMethod.Unspecified)
    {
        // 問題剛放上去，還沒排版
        UpdateLayout();
        if (_shown?.OtherProblems is not null)
        {
            this.BringIntoView(new Rect(0, 0, 1, 1));
            return;
        }

        var row = this.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.DataContext is FieldModel { Problem: not null } && b.Classes.Contains("setting") && b.IsEffectivelyVisible);
        row?.GetVisualDescendants().OfType<InputElement>().FirstOrDefault(i => i is { Focusable: true, IsEffectivelyEnabled: true, IsEffectivelyVisible: true })?.Focus(method);
        row?.BringIntoView();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FooterProperty)
            ShowFooter();
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_shown == DataContext)
            return;
        _shown?.CancelLoading();
        _shown = DataContext as FormModel;
        ShowFooter();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _shown?.CancelLoading();
    }

    private void ShowFooter()
    {
        if (_shown is not null)
            _shown.Sections[0].HasFooter = Footer is not null;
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
