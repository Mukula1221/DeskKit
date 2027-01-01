using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeskKit.Core.Text;

namespace DeskKit.Core.SignIn;

/// <summary>
/// 讓使用者在自己的瀏覽器登入別的服務，拿到可以用那個服務的通行碼。你的程式從頭到尾看不到使用者的密碼。
/// 用的是 OAuth 2.0 的 authorization code 加上 PKCE（RFC 8252、RFC 7636），適合沒有密鑰的桌面程式。
/// </summary>
/// <remarks>
/// <para>
/// 登入時在這台電腦上開一個暫時的 port，只收自己電腦的連線，等瀏覽器把一次性的代碼帶回來，拿到、時間到或取消就關掉。
/// 代碼要配上這一次登入產生的驗證值才換得到東西，別的程式攔到代碼也沒有用。
/// </para>
/// <para>
/// 用到的資料只有 <see cref="SignInService"/> 裡的兩個網址。不會自己存任何東西，長期的登入資料由呼叫的程式存進 <see cref="Secrets.ISecretStore"/>。
/// 時間都透過建構時給的 <see cref="TimeProvider"/>。可以從多個執行緒同時呼叫，同時登入好幾個帳號也可以。
/// </para>
/// </remarks>
public sealed class BrowserSignIn : IDisposable
{
    private const int MaxReplyBytes = 1024 * 1024;

    private static readonly TimeSpan ReplyPatience = TimeSpan.FromSeconds(30);

    // 服務沒有說多久失效時用的
    private static readonly TimeSpan UsualLifetime = TimeSpan.FromHours(1);

    // 換新時收到這幾個，代表要使用者自己再登入一次
    private static readonly string[] NeedsUser = ["invalid_grant", "interaction_required", "login_required", "consent_required"];

    private readonly SignInService _service;
    private readonly string _appName;
    private readonly TimeProvider _time;
    private readonly HttpClient _client;

    /// <summary>準備登入，還不會連線。</summary>
    /// <param name="service">要登入的服務。</param>
    /// <param name="appName">你的程式的名稱，顯示在登入完的網頁上。</param>
    /// <param name="time">逾時和到期用的時間。</param>
    /// <param name="handler">
    /// 送出請求的 handler，測試時換掉網路用。要關掉自動轉址。null 的話用關掉自動轉址和 cookie 的 <see cref="SocketsHttpHandler"/>，proxy 照系統設定。
    /// 交給這個物件後由它 Dispose。
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="service"/>、<paramref name="appName"/> 或 <paramref name="time"/> 是 null。</exception>
    /// <exception cref="ArgumentException">服務的網址不是 https，或沒有程式編號。</exception>
    public BrowserSignIn(SignInService service, string appName, TimeProvider time, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(appName);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentException.ThrowIfNullOrEmpty(service.ClientId, nameof(service));
        if (!IsHttps(service.AuthorizeAddress) || !IsHttps(service.TokenAddress)) throw new ArgumentException("登入和換通行碼的網址都要是 https。", nameof(service));

        _service = service;
        _appName = appName;
        _time = time;
        _client = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = MaxReplyBytes,
        };
    }

    /// <summary>使用者最多可以花多久登入，超過丟 <see cref="SignInFailure.TimedOut"/>。預設 5 分鐘。</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>打開登入的網頁，等使用者登入完。</summary>
    /// <param name="openBrowser">用使用者的瀏覽器打開這個網址。在呼叫的執行緒上、這個方法返回之前就會呼叫。丟的例外會原樣丟出去。</param>
    /// <param name="account">先幫使用者填好的帳號。使用者還是可以換成別的，所以登入完要自己確認是不是同一個。null 是不填。</param>
    /// <param name="cancel">取消。瀏覽器的網頁不會跟著關掉。</param>
    /// <returns>通行碼和長期的登入資料。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="openBrowser"/> 是 null。</exception>
    /// <exception cref="SignInException">沒有登入成功。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancel"/> 取消了。</exception>
    public async Task<SignInTokens> SignInAsync(Action<Uri> openBrowser, string? account = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(openBrowser);

        var (verifier, state) = (RandomText(), RandomText());
        string redirect;
        IReadOnlyDictionary<string, string> reply;
        using (var listener = Listen())
        {
            redirect = listener.Address.OriginalString;
            openBrowser(LoginPage(redirect, verifier, state, account));

            using var timeout = new CancellationTokenSource(Patience, _time);
            using var either = CancellationTokenSource.CreateLinkedTokenSource(cancel, timeout.Token);
            try
            {
                reply = await listener.WaitAsync(state, DonePage, either.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new SignInException(SignInFailure.TimedOut, $"等了 {Patience.TotalMinutes:0.#} 分鐘，使用者還沒有在瀏覽器登入完。");
            }
        }

        if (reply.TryGetValue("error", out var error))
            throw Failed(error == "access_denied" ? SignInFailure.Declined : SignInFailure.Refused, "登入的網頁", error, reply.GetValueOrDefault("error_description"));

        return await AskAsync(
            new()
            {
                ["grant_type"] = "authorization_code", ["code"] = reply["code"], ["redirect_uri"] = redirect, ["code_verifier"] = verifier,
            },
            oldRefreshToken: null, cancel).ConfigureAwait(false);
    }

    /// <summary>用長期的登入資料換新的通行碼，不用使用者做任何事。</summary>
    /// <param name="refreshToken">上次拿到的 <see cref="SignInTokens.RefreshToken"/>。</param>
    /// <param name="cancel">取消。</param>
    /// <returns>新的通行碼。<see cref="SignInTokens.RefreshToken"/> 可能也換了，要存起來蓋掉舊的。服務沒有給新的時，是原本那一個。</returns>
    /// <exception cref="ArgumentException"><paramref name="refreshToken"/> 是 null 或空字串。</exception>
    /// <exception cref="SignInException">換不到。<see cref="SignInFailure.Expired"/> 才要請使用者重新登入，<see cref="SignInFailure.Network"/> 之後再試就好。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancel"/> 取消了。</exception>
    public Task<SignInTokens> RenewAsync(string refreshToken, CancellationToken cancel = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(refreshToken);
        return AskAsync(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken }, refreshToken, cancel);
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();

    private static RedirectListener Listen()
    {
        try
        {
            return new RedirectListener();
        }
        catch (SocketException ex)
        {
            throw new SignInException(SignInFailure.Network, "這台電腦開不了等瀏覽器回來的 port。", innerException: ex);
        }
    }

    private Uri LoginPage(string redirect, string verifier, string state, string? account)
    {
        var query = new Dictionary<string, string>
        {
            ["response_type"] = "code", ["client_id"] = _service.ClientId, ["redirect_uri"] = redirect, ["scope"] = string.Join(' ', _service.Scopes), ["state"] = state,
            ["code_challenge"] = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))), ["code_challenge_method"] = "S256",
        };
        if (!string.IsNullOrEmpty(account)) query["login_hint"] = account;

        var added = string.Join('&', query.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        var own = _service.AuthorizeAddress.Query.TrimStart('?');
        return new UriBuilder(_service.AuthorizeAddress) { Query = own.Length > 0 ? $"{own}&{added}" : added }.Uri;
    }

    // 這時候還沒換到通行碼，所以不說登入成功
    private string DonePage(IReadOnlyDictionary<string, string> reply)
    {
        var app = WebUtility.HtmlEncode(_appName);
        var text = reply.ContainsKey("error") ? "沒有登入" : "已經把登入結果交給";
        return $"""
            <!DOCTYPE html>
            <html lang="zh-Hant">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><meta name="color-scheme" content="light dark"><title>{app}</title></head>
            <body style="font-family: system-ui, sans-serif; margin: 20vh auto 0; max-width: 24em; padding: 0 1em; text-align: center">
            <p style="font-size: 1.25em">{text} {app}</p>
            <p>可以關掉這個分頁了。</p>
            </body>
            </html>
            """;
    }

    private async Task<SignInTokens> AskAsync(Dictionary<string, string> form, string? oldRefreshToken, CancellationToken cancel)
    {
        form["client_id"] = _service.ClientId;
        form["scope"] = string.Join(' ', _service.Scopes);

        var (status, body) = await PostAsync(form, cancel).ConfigureAwait(false);
        if ((int)status >= 500 || status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout)
            throw new SignInException(SignInFailure.Network, $"登入的服務暫時不能用（{(int)status}）。");

        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            // 服務自己一定回 JSON。收到網頁的話，多半是中間的 proxy 擋住了。不帶內層例外，裡面可能有通行碼
            throw new SignInException(SignInFailure.Network, $"收到的不是登入服務的回應（{(int)status}）。");
        }

        using (json)
        {
            var reply = json.RootElement;
            if (status != HttpStatusCode.OK)
            {
                var error = Text(reply, "error");
                var mustSignIn = oldRefreshToken is not null && NeedsUser.Contains(error);
                throw Failed(mustSignIn ? SignInFailure.Expired : SignInFailure.Refused, $"登入的服務（{(int)status}）", error, Text(reply, "error_description"));
            }

            if (Text(reply, "access_token") is not { Length: > 0 } access || !"Bearer".Equals(Text(reply, "token_type"), StringComparison.OrdinalIgnoreCase))
                throw new SignInException(SignInFailure.Refused, "登入的服務沒有給看得懂的通行碼。");

            return new SignInTokens(access, Text(reply, "refresh_token") is { Length: > 0 } refresh ? refresh : oldRefreshToken, _time.GetUtcNow() + LifetimeIn(reply));
        }
    }

    private async Task<(HttpStatusCode Status, string Body)> PostAsync(Dictionary<string, string> form, CancellationToken cancel)
    {
        using var timeout = new CancellationTokenSource(ReplyPatience, _time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancel, timeout.Token);
        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var response = await _client.PostAsync(_service.TokenAddress, content, either.Token).ConfigureAwait(false);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(either.Token).ConfigureAwait(false));
        }
        catch (Exception ex) when (!cancel.IsCancellationRequested && ex is HttpRequestException or IOException or OperationCanceledException)
        {
            throw new SignInException(SignInFailure.Network, "連不到登入的服務。", innerException: ex);
        }
    }

    // 有的服務把秒數寫成文字
    private static TimeSpan LifetimeIn(JsonElement reply)
    {
        if (!reply.TryGetProperty("expires_in", out var value)) return UsualLifetime;
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ? TimeSpan.FromSeconds(seconds) : UsualLifetime;
    }

    private static string? Text(JsonElement reply, string name) =>
        reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static SignInException Failed(SignInFailure failure, string who, string? error, string? description)
    {
        var code = string.IsNullOrWhiteSpace(error) ? null : DisplayText.Clean(error, 100);
        return new SignInException(failure, $"{who}說：{code ?? "沒有說明原因"}。", code, string.IsNullOrWhiteSpace(description) ? null : DisplayText.Clean(description, 1000));
    }

    private static string RandomText() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    private static bool IsHttps(Uri? address) => address is { IsAbsoluteUri: true } && address.Scheme == Uri.UriSchemeHttps;
}
