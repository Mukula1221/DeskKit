using DeskKit.Forms;

namespace DeskKit.UI.Forms;

/// <summary>在瀏覽器登入才拿得到的密碼。拿到之後和打的密碼一樣，放在 <see cref="SecretFieldModel.Typed"/> 等使用者按儲存。</summary>
/// <param name="field">欄位，<see cref="SettingField.SignIn"/> 不是 null。</param>
/// <param name="signIn">打開瀏覽器，等使用者登入完，回傳要存起來的登入資料。</param>
/// <param name="who">現在填的是誰，例如帳號和程式編號。登入之後改了，拿到的就不能用。</param>
internal sealed class SignInFieldModel(SettingField field, Func<string, CancellationToken, Task<string>> signIn, Func<string> who) : SecretFieldModel(field)
{
    private const string Changed = "上面的內容改過了，請再登入一次。";

    private CancellationTokenSource? _signingIn;
    private string? _signedInAs;

    public bool IsSigningIn => _signingIn is not null;

    public string ButtonText => IsSignedIn ? "重新登入" : "用瀏覽器登入";

    public string? StatusText => IsSigningIn ? "等你在瀏覽器登入…" : IsSignedIn ? "已登入" : null;

    /// <summary>螢幕報讀程式要聽得出是哪一欄的按鈕。</summary>
    public string ButtonName => $"{Definition.Label}：{ButtonText}";

    public string CancelName => $"{Definition.Label}：取消登入";

    public override bool FillsWidth => false;

    public override string? Placeholder => null;

    protected override string? Note => StatusText;

    private bool IsSignedIn => !string.IsNullOrEmpty(Typed) || IsSaved;

    /// <summary>請使用者登入。失敗時寫在 <see cref="FieldModel.Problem"/>，不會丟例外，原本登入過的留著。已經在登入的話不做任何事。</summary>
    public async Task SignInAsync()
    {
        if (_signingIn is not null)
            return;

        var (signingIn, asked) = (new CancellationTokenSource(), who());
        SetSigningIn(signingIn);
        Problem = null;
        try
        {
            var login = signIn(Key, signingIn.Token);
            IgnoreLateError(login);
            var secret = await login.WaitAsync(signingIn.Token);
            if (_signingIn != signingIn)
                return;

            if (who() != asked)
            {
                Problem = Changed;
                return;
            }

            _signedInAs = asked;
            Typed = secret;
        }
        catch (Exception e) when (_signingIn == signingIn)
        {
            Problem = Readable(MessageOf(e), whenEmpty: "登入失敗，沒有說明原因。");
        }
        catch (Exception)
        {
            // 使用者取消了，或表單已經不在畫面上
        }
        finally
        {
            if (_signingIn == signingIn)
                SetSigningIn(null);
        }
    }

    /// <summary>不等了。之後才回來的結果不理會。</summary>
    public void CancelSignIn()
    {
        if (_signingIn is not { } signingIn)
            return;
        SetSigningIn(null);
        IgnoreLateError(signingIn.CancelAsync());
    }

    /// <summary>使用者改了別的欄位。拿到的登入資料是別人的話就丟掉。</summary>
    public void ForgetIfSomeoneElse()
    {
        if (string.IsNullOrEmpty(Typed) || who() == _signedInAs)
            return;
        Forget();
        Problem = Changed;
    }

    protected override void OnStateChanged()
    {
        OnPropertyChanged(nameof(IsSigningIn));
        OnPropertyChanged(nameof(ButtonText));
        OnPropertyChanged(nameof(ButtonName));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(Description));
    }

    private void SetSigningIn(CancellationTokenSource? signingIn)
    {
        _signingIn = signingIn;
        OnStateChanged();
    }
}
