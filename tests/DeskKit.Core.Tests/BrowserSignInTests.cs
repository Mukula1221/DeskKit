using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using DeskKit.Core.SignIn;
using Microsoft.Extensions.Time.Testing;

namespace DeskKit.Core.Tests;

public sealed class BrowserSignInTests : IDisposable
{
    private const string Access = "access-1234";
    private const string Refresh = "refresh-5678";
    private const string Code = "code-9012";

    private static readonly SignInService Service = new(
        new Uri("https://login.example.com/authorize?audience=mail"), new Uri("https://login.example.com/token"), "client-1", ["mail.read", "offline_access"]);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly FakeSite _site = new();
    private readonly HttpClient _browser = new(new SocketsHttpHandler { AllowAutoRedirect = false });
    private readonly BrowserSignIn _signIn;

    public BrowserSignInTests() => _signIn = new BrowserSignIn(Service, "我的<程式>", _time, _site);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _signIn.Dispose();
        _browser.Dispose();
    }

    [Fact]
    public async Task SignIn_OpensTheLoginPage_ThenTradesTheCodeForTokens()
    {
        var (signingIn, page) = Start("ming@example.com");

        Assert.Equal("https://login.example.com/authorize", page.Address.GetLeftPart(UriPartial.Path));
        Assert.Equal("mail", page["audience"]);
        Assert.Equal(("code", "client-1", "mail.read offline_access"), (page["response_type"], page["client_id"], page["scope"]));
        Assert.Equal(("S256", "ming@example.com"), (page["code_challenge_method"], page["login_hint"]));
        Assert.StartsWith("http://localhost:", page["redirect_uri"]);
        Assert.Empty(_site.Forms);

        var reply = await _browser.GetAsync(page.Back($"code={Code}"), Ct);
        var tokens = await signingIn;

        Assert.Equal((Access, Refresh), (tokens.AccessToken, tokens.RefreshToken));
        Assert.Equal(_time.GetUtcNow().AddSeconds(3599), tokens.ExpiresAt);

        var form = Assert.Single(_site.Forms);
        Assert.Equal(("authorization_code", Code, "client-1"), (form["grant_type"], form["code"], form["client_id"]));
        Assert.Equal(page["redirect_uri"], form["redirect_uri"]);
        Assert.Equal(page["code_challenge"], Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]))));
        Assert.False(form.ContainsKey("client_secret"));

        // 名稱是程式給的，也不能變成網頁的標籤
        var html = await reply.Content.ReadAsStringAsync(Ct);
        Assert.Contains("我的&lt;程式&gt;", html);
        Assert.DoesNotContain(Code, html);
        Assert.Equal("no-store", reply.Headers.CacheControl?.ToString());
        await AssertClosedAsync(page);
    }

    [Fact]
    public void SignIn_WithoutAnAccount_DoesNotSuggestOne()
    {
        using var stop = new CancellationTokenSource();
        var (_, page) = Start(null, stop.Token);
        Assert.Null(page["login_hint"]);
        stop.Cancel();
    }

    // 每次登入的驗證值都不一樣，不然攔到一次就能重複用
    [Fact]
    public async Task SignIn_UsesNewSecretsEveryTime()
    {
        using var stop = new CancellationTokenSource();
        var (first, one) = Start(null, stop.Token);
        var (second, two) = Start(null, stop.Token);

        Assert.NotEqual(one["state"], two["state"]);
        Assert.NotEqual(one["code_challenge"], two["code_challenge"]);
        Assert.NotEqual(one["redirect_uri"], two["redirect_uri"]);
        Assert.True(one["state"]!.Length >= 32);

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
    }

    [Theory]
    [InlineData("error=access_denied&error_description=The+user+said+no", SignInFailure.Declined, "access_denied")]
    [InlineData("error=invalid_scope&error_description=Unknown%20scope", SignInFailure.Refused, "invalid_scope")]
    public async Task SignIn_ErrorFromTheLoginPage_IsReported(string query, SignInFailure failure, string code)
    {
        var (signingIn, page) = Start();

        await _browser.GetAsync(page.Back(query), Ct);

        var error = await Assert.ThrowsAsync<SignInException>(() => signingIn);
        Assert.Equal((failure, code), (error.Failure, error.Code));
        Assert.NotNull(error.Description);
        Assert.DoesNotContain(error.Description, error.Message);
        Assert.Empty(_site.Forms);
        await AssertClosedAsync(page);
    }

    [Fact]
    public async Task SignIn_TimesOut_AfterFiveMinutes()
    {
        var (signingIn, page) = Start();

        _time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        await Task.Delay(50, Ct);
        Assert.False(signingIn.IsCompleted);
        _time.Advance(TimeSpan.FromSeconds(2));

        Assert.Equal(SignInFailure.TimedOut, (await Assert.ThrowsAsync<SignInException>(() => signingIn)).Failure);
        await AssertClosedAsync(page);
    }

    [Fact]
    public async Task SignIn_Cancelled_StopsWaiting()
    {
        using var stop = new CancellationTokenSource();
        var (signingIn, page) = Start(null, stop.Token);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signingIn);
        await AssertClosedAsync(page);
    }

    [Fact]
    public async Task SignIn_BrowserCannotOpen_StopsWaiting()
    {
        Page? page = null;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _signIn.SignInAsync(
            address =>
            {
                page = new Page(address);
                throw new InvalidOperationException("打不開瀏覽器");
            }, null, Ct));
        await AssertClosedAsync(page!);
    }

    // 別的程式會連剛打開的 port，瀏覽器也會先要網站圖示。都不能當成登入結果，也不能佔住
    [Fact]
    public async Task SignIn_IgnoresEverythingElse_ThenStillWorks()
    {
        var (signingIn, page) = Start();
        var port = page.Port;

        // 瀏覽器連 localhost 時走 IPv4 或 IPv6 都有可能，兩邊都佔住。排隊處理的話要等 10 秒才輪得到瀏覽器
        List<TcpClient> silent = [.. ListenersOn(port).Select(address => new TcpClient(new IPEndPoint(address, port).AddressFamily))];
        foreach (var (client, address) in silent.Zip(ListenersOn(port))) await client.ConnectAsync(address, port, Ct);
        using var quick = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        quick.CancelAfter(TimeSpan.FromSeconds(5));
        using var garbage = new TcpClient();
        await garbage.ConnectAsync(IPAddress.Loopback, port, Ct);
        await garbage.GetStream().WriteAsync(new byte[] { 0x16, 0x03, 0x01, 0x00, 0xFF, 0x0D, 0x0A, 0x0D, 0x0A }, Ct);
        using var endless = new TcpClient();
        await endless.ConnectAsync(IPAddress.Loopback, port, Ct);
        await endless.GetStream().WriteAsync(Encoding.ASCII.GetBytes("GET /?state=" + new string('a', 40_000)), Ct);

        string[] others =
        [
            "/favicon.ico",
            "/",
            $"/?code={Code}",
            $"/?code=evil&state={page["state"]![..^1]}",
            $"/?state={page["state"]}",
            $"/other?code=evil&state={page["state"]}",
        ];
        foreach (var other in others)
            Assert.Equal(HttpStatusCode.NotFound, (await _browser.GetAsync($"http://localhost:{port}{other}", quick.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _browser.PostAsync(page.Back("code=evil"), new StringContent("x"), quick.Token)).StatusCode);
        Assert.False(signingIn.IsCompleted);
        Assert.Empty(_site.Forms);

        await _browser.GetAsync(page.Back($"code={Code}"), quick.Token);

        Assert.Equal(Access, (await signingIn).AccessToken);
        Assert.Equal(Code, Assert.Single(_site.Forms)["code"]);
        silent.ForEach(client => client.Dispose());
    }

    [Fact]
    public async Task SignIn_ListensOnThisComputerOnly()
    {
        using var stop = new CancellationTokenSource();
        var (_, page) = Start(null, stop.Token);

        var listening = ListenersOn(page.Port);

        Assert.Contains(IPAddress.Loopback, listening);
        Assert.All(listening, address => Assert.True(IPAddress.IsLoopback(address), $"別的電腦連得到 {address}"));
        await stop.CancelAsync();
    }

    [Theory]
    [InlineData(400, """{"error":"invalid_grant","error_description":"bad code for ming@example.com"}""", SignInFailure.Refused)]
    [InlineData(401, """{"error":"invalid_client"}""", SignInFailure.Refused)]
    [InlineData(400, """{"error":12}""", SignInFailure.Refused)]
    [InlineData(200, """{"token_type":"mac","access_token":"access-1234","expires_in":3599}""", SignInFailure.Refused)]
    [InlineData(200, """{"token_type":"Bearer","expires_in":3599}""", SignInFailure.Refused)]
    [InlineData(200, "[]", SignInFailure.Refused)]
    [InlineData(500, """{"error":"server_error"}""", SignInFailure.Network)]
    [InlineData(429, """{"error":"slow_down"}""", SignInFailure.Network)]
    [InlineData(403, "<html>公司的 proxy 擋住了</html>", SignInFailure.Network)]
    [InlineData(302, "", SignInFailure.Network)]
    public async Task SignIn_TradingFails(int status, string body, SignInFailure failure)
    {
        _site.Reply = () => Reply(status, body);
        var (signingIn, page) = Start();

        await _browser.GetAsync(page.Back($"code={Code}"), Ct);

        var error = await Assert.ThrowsAsync<SignInException>(() => signingIn);
        Assert.Equal(failure, error.Failure);
        AssertNoSecrets(error);
        Assert.DoesNotContain("ming@example.com", error.ToString());
    }

    [Fact]
    public async Task Renew_ReturnsTheNewOnes()
    {
        _site.Reply = () => Reply(200, """{"token_type":"bearer","access_token":"access-new","refresh_token":"refresh-new","expires_in":"1200"}""");

        var tokens = await _signIn.RenewAsync(Refresh, Ct);

        Assert.Equal(("access-new", "refresh-new", _time.GetUtcNow().AddSeconds(1200)), (tokens.AccessToken, tokens.RefreshToken, tokens.ExpiresAt));
        var form = Assert.Single(_site.Forms);
        Assert.Equal(("refresh_token", Refresh, "client-1", "mail.read offline_access"), (form["grant_type"], form["refresh_token"], form["client_id"], form["scope"]));
    }

    // 有的服務不會每次都給新的。當成沒有的話，下次就換不了，使用者要重新登入
    [Fact]
    public async Task Renew_KeepsTheOldOne_WhenNoNewOneComes()
    {
        _site.Reply = () => Reply(200, """{"token_type":"Bearer","access_token":"access-new"}""");

        var tokens = await _signIn.RenewAsync(Refresh, Ct);

        Assert.Equal(Refresh, tokens.RefreshToken);
        Assert.Equal(_time.GetUtcNow().AddHours(1), tokens.ExpiresAt);
    }

    [Theory]
    [InlineData(400, """{"error":"invalid_grant"}""", SignInFailure.Expired)]
    [InlineData(400, """{"error":"interaction_required"}""", SignInFailure.Expired)]
    [InlineData(400, """{"error":"invalid_client"}""", SignInFailure.Refused)]
    [InlineData(503, "", SignInFailure.Network)]
    public async Task Renew_Fails(int status, string body, SignInFailure failure)
    {
        _site.Reply = () => Reply(status, body);

        var error = await Assert.ThrowsAsync<SignInException>(() => _signIn.RenewAsync(Refresh, Ct));

        Assert.Equal(failure, error.Failure);
        AssertNoSecrets(error);
    }

    [Fact]
    public async Task Renew_Offline_IsANetworkProblem()
    {
        _site.Reply = () => throw new HttpRequestException("沒有網路");
        Assert.Equal(SignInFailure.Network, (await Assert.ThrowsAsync<SignInException>(() => _signIn.RenewAsync(Refresh, Ct))).Failure);
    }

    [Fact]
    public async Task Renew_StopsWaiting_AfterThirtySeconds()
    {
        _site.Hangs = true;
        var renewing = _signIn.RenewAsync(Refresh, Ct);
        await _site.Asked;

        _time.Advance(TimeSpan.FromSeconds(31));

        Assert.Equal(SignInFailure.Network, (await Assert.ThrowsAsync<SignInException>(() => renewing)).Failure);
    }

    [Theory]
    [InlineData("http://login.example.com/authorize", "https://login.example.com/token", "client-1")]
    [InlineData("https://login.example.com/authorize", "http://login.example.com/token", "client-1")]
    [InlineData("https://login.example.com/authorize", "https://login.example.com/token", "")]
    public void UnsafeService_IsRefused(string authorize, string token, string client) =>
        Assert.ThrowsAny<ArgumentException>(() => new BrowserSignIn(new SignInService(new Uri(authorize), new Uri(token), client, ["mail.read"]), "MyApp", _time));

    [Fact]
    public void Tokens_AreNotPrinted()
    {
        var text = new SignInTokens(Access, Refresh, _time.GetUtcNow()).ToString();
        Assert.DoesNotContain(Access, text);
        Assert.DoesNotContain(Refresh, text);
    }

    private (Task<SignInTokens> SigningIn, Page Page) Start(string? account = null, CancellationToken? cancel = null)
    {
        Page? page = null;
        var signingIn = _signIn.SignInAsync(address => page = new Page(address), account, cancel ?? Ct);
        if (signingIn.IsFaulted) signingIn.GetAwaiter().GetResult();
        Assert.NotNull(page);
        return (signingIn, page);
    }

    private static async Task AssertClosedAsync(Page page)
    {
        var waited = Stopwatch.StartNew();
        while (ListenersOn(page.Port).Count > 0)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(5), "登入結束了，port 還開著");
            await Task.Delay(20, Ct);
        }
    }

    // 不用連看看的方式：Windows 連一個關掉的 port 要等 2 秒才會說連不上
    private static List<IPAddress> ListenersOn(int port) =>
        [.. IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(l => l.Port == port).Select(l => l.Address)];

    private static void AssertNoSecrets(Exception error)
    {
        foreach (var secret in new[] { Access, Refresh, Code }) Assert.DoesNotContain(secret, error.ToString());
    }

    private static HttpResponseMessage Reply(int status, string body) => new((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static Dictionary<string, string> Parse(string query) => query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.Split('=', 2)).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));

    /// <summary>程式打開的登入網頁。</summary>
    private sealed class Page(Uri address)
    {
        private readonly Dictionary<string, string> _query = Parse(address.Query);

        public Uri Address => address;

        public int Port => new Uri(this["redirect_uri"]!).Port;

        public string? this[string name] => _query.GetValueOrDefault(name);

        /// <summary>登入完之後，服務叫瀏覽器打開的網址。</summary>
        public Uri Back(string query) => new($"{this["redirect_uri"]}?{query}&state={Uri.EscapeDataString(this["state"]!)}");
    }

    private sealed class FakeSite : HttpMessageHandler
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<Dictionary<string, string>> Forms { get; } = [];

        public Func<HttpResponseMessage> Reply { get; set; } =
            () => BrowserSignInTests.Reply(200, $$"""{"token_type":"Bearer","access_token":"{{Access}}","refresh_token":"{{Refresh}}","expires_in":3599}""");

        public bool Hangs { get; set; }

        public Task Asked => _asked.Task;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal((HttpMethod.Post, Service.TokenAddress), (request.Method, request.RequestUri));
            Forms.Add(Parse(await request.Content!.ReadAsStringAsync(cancellationToken)));
            _asked.TrySetResult();
            if (Hangs) await Task.Delay(Timeout.Infinite, cancellationToken);
            return Reply();
        }
    }
}
