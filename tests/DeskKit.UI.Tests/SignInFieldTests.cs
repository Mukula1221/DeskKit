using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DeskKit.Core.Look;
using DeskKit.Forms;
using DeskKit.UI.Forms;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

/// <summary>「用瀏覽器登入」的密碼欄位。</summary>
public sealed class SignInFieldTests
{
    private static readonly SettingField[] Fields =
    [
        new("client", "程式編號", FieldKind.Text)
        {
            IsRequired = true, IsIdentity = true, Steps = ["到 example.com 註冊，種類選「桌面程式」。", "把編號貼到這裡。"],
        },
        new("account", "帳號", FieldKind.Text) { IsRequired = true, IsIdentity = true },
        new("signIn", "範例帳號", FieldKind.Secret)
        {
            IsRequired = true,
            SignIn = new(new Uri("https://login.example.com/authorize"), new Uri("https://login.example.com/token"), ["mail.read"], "client") { AccountKey = "account" },
        },
        new("note", "備註", FieldKind.Text),
    ];

    private readonly List<CancellationToken> _asked = [];
    private TaskCompletionSource<string> _login = new();

    [Fact]
    public async Task SignedIn_BecomesATypedSecret()
    {
        var form = Create();
        var field = Field(form);
        Assert.Equal(("用瀏覽器登入", null, false), (field.ButtonText, field.StatusText, form.HasChanges));

        var signingIn = field.SignInAsync();
        Assert.Equal((true, "等你在瀏覽器登入…"), (field.IsSigningIn, field.StatusText));
        Assert.Empty(form.TypedSecrets);

        _login.SetResult("refresh-1234");
        await signingIn;

        Assert.Equal(("重新登入", "已登入", false), (field.ButtonText, field.StatusText, field.IsSigningIn));
        Assert.Equal("refresh-1234", form.TypedSecrets["signIn"]);
        Assert.True(form.HasChanges);
        Assert.DoesNotContain("signIn", form.Values.Keys);

        form.ForgetTypedSecrets();
        Assert.Empty(form.TypedSecrets);
        Assert.Equal("用瀏覽器登入", field.ButtonText);
    }

    [Fact]
    public void SavedSignIn_IsShown() => Assert.Equal(("重新登入", "已登入"), (Field(Create(_ => true)).ButtonText, Field(Create(_ => true)).StatusText));

    // 登入資料在表單打開之後才失效，畫面不能還說已登入
    [Fact]
    public void SavedSignIn_ThatStopsWorking_AsksAgain()
    {
        var isSaved = true;
        var form = Create(_ => isSaved);
        Assert.Equal("已登入", Field(form).StatusText);

        isSaved = false;
        form.RefreshSavedSecrets();

        Assert.Equal(("用瀏覽器登入", null), (Field(form).ButtonText, Field(form).StatusText));
    }

    // 登入的是舊的帳號，存到新帳號的話之後一直登入失敗，使用者看不出為什麼
    [Theory, InlineData("account"), InlineData("client")]
    public async Task ChangingWhoYouAre_ForgetsTheSignIn(string key)
    {
        var form = Create();
        var field = Field(form);
        _login.SetResult("refresh-1234");
        await field.SignInAsync();

        Text(form, "note").Text = "不影響";
        Assert.Single(form.TypedSecrets);

        Text(form, key).Text = "換了一個";

        Assert.Empty(form.TypedSecrets);
        Assert.Equal(("用瀏覽器登入", "上面的內容改過了，請再登入一次。"), (field.ButtonText, field.Problem));
    }

    [Fact]
    public async Task ChangingWhoYouAre_WhileSigningIn_ForgetsTheSignIn()
    {
        var form = Create();
        var signingIn = Field(form).SignInAsync();

        Text(form, "account").Text = "amy@example.com";
        _login.SetResult("refresh-1234");
        await signingIn;

        Assert.Empty(form.TypedSecrets);
        Assert.Equal("上面的內容改過了，請再登入一次。", Field(form).Problem);
    }

    [Fact]
    public async Task Failure_ShowsTheReason_AndKeepsTheOldOne()
    {
        var form = Create();
        var field = Field(form);
        _login.SetResult("refresh-1234");
        await field.SignInAsync();

        _login = new();
        _login.SetException(new InvalidOperationException("沒有完成登入，請再按一次"));
        await field.SignInAsync();

        Assert.Equal("沒有完成登入，請再按一次", field.Problem);
        Assert.Equal("refresh-1234", form.TypedSecrets["signIn"]);
        Assert.False(field.IsSigningIn);

        _login = new();
        var again = field.SignInAsync();
        Assert.Null(field.Problem);
        _login.SetResult("refresh-5678");
        await again;
        Assert.Equal("refresh-5678", form.TypedSecrets["signIn"]);
    }

    [Fact]
    public async Task Cancelled_GoesBack_AndIgnoresALateAnswer()
    {
        var form = Create();
        var field = Field(form);
        var signingIn = field.SignInAsync();
        await field.SignInAsync();
        Assert.Single(_asked);

        field.CancelSignIn();
        await signingIn;
        _login.SetResult("late");

        Assert.True(_asked[0].IsCancellationRequested);
        Assert.Equal(("用瀏覽器登入", null, null), (field.ButtonText, field.StatusText, field.Problem));
        Assert.Empty(form.TypedSecrets);
    }

    [Fact]
    public void WithoutAWayToSignIn_TheFormIsRefused() =>
        Assert.Throws<ArgumentException>(() => new FormModel(Fields, new Dictionary<string, string>(), (_, _) => false, (_, _) => throw new NotSupportedException()));

    [Fact]
    public Task Buttons_SignInAndCancel_AndKeepTheKeyboardFocus() => HeadlessApp.RunAsync(async () =>
    {
        var form = Create();
        using var window = new FormWindow(form);

        window.Click(Button(window, "範例帳號：用瀏覽器登入"));
        Assert.Single(_asked);
        Assert.True(window.IsShown("等你在瀏覽器登入…"));
        Assert.False(window.HasInput("範例帳號：用瀏覽器登入"));

        window.Click(Button(window, "範例帳號：取消登入"));
        await HeadlessApp.Until(() => window.HasInput("範例帳號：用瀏覽器登入"));
        Assert.Empty(form.TypedSecrets);

        // 按了之後按鈕會換掉，不還給它焦點的話，用鍵盤的人要從最前面重新走一次
        _login = new();
        var button = Button(window, "範例帳號：用瀏覽器登入");
        button.Focus(NavigationMethod.Tab);
        window.Press(PhysicalKey.Enter);
        Assert.Same(Button(window, "範例帳號：取消登入"), window.FocusManager!.GetFocusedElement());
        _login.SetResult("refresh-1234");
        await HeadlessApp.Until(() => window.HasInput("範例帳號：重新登入"));
        Assert.Same(Button(window, "範例帳號：重新登入"), window.FocusManager!.GetFocusedElement());
        Assert.True(window.IsShown("已登入"));
    });

    [Fact]
    public Task LeavingTheScreen_Cancels() => HeadlessApp.RunAsync(async () =>
    {
        using var window = new FormWindow(Create());
        window.Click(Button(window, "範例帳號：用瀏覽器登入"));

        window.Scroll.Content = null;

        await HeadlessApp.Until(() => _asked[0].IsCancellationRequested);
    });

    [Fact]
    public Task Steps_AreNumbered_AndReadOut() => HeadlessApp.Run(() =>
    {
        using var window = new FormWindow(Create());
        Assert.True(window.IsShown("1."));
        Assert.True(window.IsShown("到 example.com 註冊，種類選「桌面程式」。"));
        Assert.True(window.IsShown("2."));
        Assert.Contains("1. 到 example.com 註冊，種類選「桌面程式」。", AutomationProperties.GetHelpText(window.Input<TextBox>("程式編號（必填）")));
    });

    [Fact]
    public Task EveryLook_IsReadable() => HeadlessApp.RunAsync(async () =>
    {
        var form = Create();
        using var window = new FormWindow(form, width: 460, height: 620);
        window.Click(Button(window, "範例帳號：用瀏覽器登入"));
        foreach (var state in new[] { "waiting", "done" })
        {
            foreach (var look in Looks.All)
            {
                window.Look.Apply(look);
                window.UpdateLayout();
                Readable.Check(window, window.Look.Colors, $"{look}", window);
                if (look.Accent == AccentColor.Teal) Picture.Of(window, $"signin-{state}-{look.Style}-{look.Mode}.png".ToLowerInvariant());
            }

            _login.TrySetResult("refresh-1234");
            await HeadlessApp.Until(() => window.HasInput("範例帳號：重新登入"));
        }
    });

    private FormModel Create(Func<string, bool>? hasSaved = null) => new(
        Fields, new Dictionary<string, string> { ["client"] = "client-1", ["account"] = "ming@example.com" }, (key, _) => hasSaved?.Invoke(key) ?? false,
        (_, _) => throw new NotSupportedException(),
        (key, cancel) =>
        {
            Assert.Equal("signIn", key);
            _asked.Add(cancel);
            return _login.Task;
        });

    private static SignInFieldModel Field(FormModel form) => Assert.IsType<SignInFieldModel>(form.Fields.Single(f => f.Key == "signIn"));

    private static TextFieldModel Text(FormModel form, string key) => Assert.IsType<TextFieldModel>(form.Fields.Single(f => f.Key == key));

    private static Button Button(FormWindow window, string name) => window.Input<Button>(name);
}
