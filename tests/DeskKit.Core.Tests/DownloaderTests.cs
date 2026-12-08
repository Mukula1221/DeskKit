using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Security.Cryptography;
using DeskKit.Core.Updates;
using Microsoft.Extensions.Time.Testing;

namespace DeskKit.Core.Tests;

public sealed class DownloaderTests : IDisposable
{
    private static readonly Uri Address = new("https://example.com/files/plugin.dnplugin");
    private static readonly byte[] Content = [.. Enumerable.Range(0, 200_000).Select(i => (byte)(i * 7))];

    private readonly TempFolder _dir = new();
    private readonly FakeTimeProvider _time = new();
    private readonly FakeHandler _handler = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task HttpAddress_IsRefused_WithoutSending()
    {
        using var downloader = Create();

        var error = await Assert.ThrowsAsync<DownloadException>(() => downloader.GetBytesAsync(new("http://example.com/a"), 100, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        Assert.Equal(DownloadFailure.UnsafeAddress, error.Failure);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task RedirectToHttp_Stops()
    {
        _handler.Respond = _ => Redirect("http://example.com/plain");
        using var downloader = Create();

        var error = await Assert.ThrowsAsync<DownloadException>(() => GetAsync(downloader));

        Assert.Equal(DownloadFailure.UnsafeAddress, error.Failure);
        Assert.Single(_handler.Requests);
    }

    [Fact]
    public async Task Redirects_AreFollowed_ToOtherHosts_AndRelativeAddresses()
    {
        _handler.Respond = r => r.RequestUri!.AbsolutePath switch
        {
            "/files/plugin.dnplugin" => Redirect("https://objects.example.net/store/1"),
            "/store/1" => Redirect("/store/2"),
            _ => Ok("abc"u8.ToArray()),
        };
        using var downloader = Create();

        Assert.Equal("abc"u8.ToArray(), await GetAsync(downloader));
        Assert.Equal("https://objects.example.net/store/2", _handler.Requests[^1].ToString());
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public async Task AtMostFiveRedirects(int redirects, bool works)
    {
        _handler.Respond = r => int.Parse(r.RequestUri!.Query.TrimStart('?') is { Length: > 0 } q ? q : "0") is var n && n < redirects
            ? Redirect($"https://example.com/next?{n + 1}")
            : Ok("ok"u8.ToArray());
        using var downloader = Create();

        if (works)
        {
            Assert.Equal("ok"u8.ToArray(), await GetAsync(downloader));
            return;
        }

        var error = await Assert.ThrowsAsync<DownloadException>(() => GetAsync(downloader));
        Assert.Equal(DownloadFailure.Http, error.Failure);
        Assert.Equal(6, _handler.Requests.Count);
    }

    [Fact]
    public async Task UserAgent_IsSent()
    {
        _handler.Respond = _ => Ok("x"u8.ToArray());
        using var downloader = Create();

        await GetAsync(downloader);

        Assert.Equal("MyApp/1.2.0", _handler.UserAgents.Single());
    }

    [Fact]
    public async Task MoreThanTheLimit_Stops()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(new byte[101])) };
        using var downloader = Create();

        var error = await Assert.ThrowsAsync<DownloadException>(() => downloader.GetBytesAsync(Address, 100, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        Assert.Equal(DownloadFailure.TooLarge, error.Failure);
    }

    [Fact]
    public async Task ContentLengthOverTheLimit_Stops()
    {
        _handler.Respond = _ => Ok(new byte[101]);
        using var downloader = Create();

        var error = await Assert.ThrowsAsync<DownloadException>(() => downloader.GetBytesAsync(Address, 100, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        Assert.Equal(DownloadFailure.TooLarge, error.Failure);
    }

    [Fact]
    public async Task HttpError_HasTheStatusCode()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        using var downloader = Create();

        var error = await Assert.ThrowsAsync<DownloadException>(() => GetAsync(downloader));

        Assert.Equal((DownloadFailure.Http, 503), (error.Failure, error.StatusCode));
    }

    [Fact]
    public async Task Unreachable_IsANetworkFailure()
    {
        _handler.Respond = _ => throw new HttpRequestException("找不到主機", new SocketExceptionLike());
        using var downloader = Create();

        var error = await Assert.ThrowsAsync<DownloadException>(() => GetAsync(downloader));

        Assert.Equal((DownloadFailure.Network, NetworkProblem.Unreachable), (error.Failure, error.Network));
    }

    [Fact]
    public async Task BadCertificate_IsNotANetworkFailure()
    {
        _handler.Respond = _ => throw new HttpRequestException("SSL", new AuthenticationException("憑證不對"));
        using var downloader = Create();

        var error = await Assert.ThrowsAsync<DownloadException>(() => GetAsync(downloader));

        Assert.Equal(DownloadFailure.Certificate, error.Failure);
    }

    [Fact]
    public async Task NoDataFor30Seconds_IsANetworkFailure_AndKeepsThePart()
    {
        var stream = new StallingStream(Content[..1000]);
        _handler.Respond = _ => Ok(stream, Content.Length);
        using var downloader = Create();
        var path = _dir.File("plugin.dnplugin");

        var download = downloader.DownloadFileAsync(Address, path, Content.Length, Sha(Content), TimeSpan.FromMinutes(5), null, TestContext.Current.CancellationToken);
        await stream.Stalled.Task.WaitAsync(TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromSeconds(29));
        Assert.False(download.IsCompleted);
        _time.Advance(TimeSpan.FromSeconds(1));

        var error = await Assert.ThrowsAsync<DownloadException>(() => download);
        Assert.Equal((DownloadFailure.Network, NetworkProblem.Stalled), (error.Failure, error.Network));
        Assert.Equal(1000, new FileInfo(path + ".part").Length);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task WholeTimeout_IsANetworkFailure()
    {
        var stream = new StallingStream([]);
        _handler.Respond = _ => Ok(stream, 10);
        using var downloader = Create();

        var get = downloader.GetBytesAsync(Address, 100, TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await stream.Stalled.Task.WaitAsync(TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromSeconds(10));

        var error = await Assert.ThrowsAsync<DownloadException>(() => get);
        Assert.Equal((DownloadFailure.Network, NetworkProblem.TimedOut), (error.Failure, error.Network));
    }

    [Fact]
    public async Task Cancelling_IsNotAFailure()
    {
        var stream = new StallingStream([]);
        _handler.Respond = _ => Ok(stream, 10);
        using var downloader = Create();
        using var cancel = new CancellationTokenSource();

        var get = downloader.GetBytesAsync(Address, 100, TimeSpan.FromSeconds(10), cancel.Token);
        await stream.Stalled.Task.WaitAsync(TestContext.Current.CancellationToken);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => get);
    }

    [Fact]
    public async Task File_IsWritten_WhenTheHashMatches_WithGrowingProgress()
    {
        _handler.Respond = _ => Ok(Content);
        using var downloader = Create();
        var path = _dir.File("plugin.dnplugin");
        var progress = new List<long>();

        await downloader.DownloadFileAsync(Address, path, Content.Length, Sha(Content), TimeSpan.FromMinutes(5), new SyncProgress(progress.Add), TestContext.Current.CancellationToken);

        Assert.Equal(Content, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".part"));
        Assert.Equal(progress.Order(), progress);
        Assert.Equal(Content.Length, progress[^1]);
    }

    [Fact]
    public async Task WrongHash_LeavesNothing()
    {
        _handler.Respond = _ => Ok(Content);
        using var downloader = Create();
        var path = _dir.File("plugin.dnplugin");

        var error = await Assert.ThrowsAsync<DownloadException>(() => downloader.DownloadFileAsync(Address, path, Content.Length, Sha([1, 2, 3]), TimeSpan.FromMinutes(5), null, TestContext.Current.CancellationToken));

        Assert.Equal(DownloadFailure.HashMismatch, error.Failure);
        Assert.Empty(Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public async Task MoreThanTheSize_Stops_AndDeletesThePart()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(Content)) };
        using var downloader = Create();
        var path = _dir.File("plugin.dnplugin");

        var error = await Assert.ThrowsAsync<DownloadException>(() => downloader.DownloadFileAsync(Address, path, 1000, Sha(Content), TimeSpan.FromMinutes(5), null, TestContext.Current.CancellationToken));

        Assert.Equal(DownloadFailure.TooLarge, error.Failure);
        Assert.Empty(Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public async Task DifferentContentLength_Stops()
    {
        _handler.Respond = _ => Ok(Content[..1000]);
        using var downloader = Create();

        var error = await Assert.ThrowsAsync<DownloadException>(() => downloader.DownloadFileAsync(Address, _dir.File("a.dnplugin"), Content.Length, Sha(Content), TimeSpan.FromMinutes(5), null, TestContext.Current.CancellationToken));

        Assert.Equal(DownloadFailure.HashMismatch, error.Failure);
        Assert.Empty(Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public async Task Part_IsResumed_With206()
    {
        var path = WritePart(1000, "\"v1\"");
        _handler.Respond = r =>
        {
            var from = r.Headers.Range!.Ranges.Single().From!.Value;
            var response = Ok(Content[(int)from..]);
            response.StatusCode = HttpStatusCode.PartialContent;
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, Content.Length - 1, Content.Length);
            return response;
        };
        using var downloader = Create();

        await DownloadAsync(downloader, path);

        var request = _handler.Messages.Single();
        Assert.Equal(1000, request.Range!.Ranges.Single().From);
        Assert.Equal("\"v1\"", request.IfRange!.EntityTag!.Tag);
        Assert.Equal(Content, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.RequestedRangeNotSatisfiable)]
    public async Task Part_StartsOver_WhenTheServerDoesNotResume(HttpStatusCode status)
    {
        var path = WritePart(1000, "\"v1\"");
        _handler.Respond = r => r.Headers.Range is not null && status != HttpStatusCode.OK ? new HttpResponseMessage(status) : Ok(Content);
        using var downloader = Create();

        await DownloadAsync(downloader, path);

        Assert.Equal(Content, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task PartWithoutETag_StartsOver_WithoutRange()
    {
        var path = WritePart(1000, null);
        _handler.Respond = _ => Ok(Content);
        using var downloader = Create();

        await DownloadAsync(downloader, path);

        Assert.Null(_handler.Messages.Single().Range);
        Assert.Equal(Content, File.ReadAllBytes(path));
    }

    private static HttpResponseMessage Redirect(string location) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };

    private static HttpResponseMessage Ok(byte[] body)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        response.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
        return response;
    }

    private static HttpResponseMessage Ok(Stream body, long length) =>
        new(HttpStatusCode.OK) { Content = new StreamContent(body) { Headers = { ContentLength = length } } };

    private static byte[] Sha(byte[] data) => SHA256.HashData(data);

    private Downloader Create() => new(_time, "MyApp/1.2.0", _handler);

    private Task<byte[]> GetAsync(Downloader downloader) =>
        downloader.GetBytesAsync(Address, 1_000_000, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

    private Task DownloadAsync(Downloader downloader, string path) =>
        downloader.DownloadFileAsync(Address, path, Content.Length, Sha(Content), TimeSpan.FromMinutes(5), null, TestContext.Current.CancellationToken);

    private string WritePart(int length, string? etag)
    {
        var path = _dir.File("plugin.dnplugin");
        File.WriteAllBytes(path + ".part", Content[..length]);
        if (etag is not null) File.WriteAllText(path + ".part.etag", etag);
        return path;
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        public List<Uri> Requests { get; } = [];

        public List<HttpRequestHeaders> Messages { get; } = [];

        public List<string> UserAgents { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            Messages.Add(request.Headers);
            UserAgents.Add(request.Headers.UserAgent.ToString());
            return Task.FromResult(Respond(request));
        }
    }

    private sealed class SocketExceptionLike : IOException;

    // 先給一段資料，之後就不再給，等到被取消
    private sealed class StallingStream(byte[] first) : MemoryStream(first)
    {
        public TaskCompletionSource Stalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await base.ReadAsync(buffer, cancellationToken);
            if (read > 0) return read;
            Stalled.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    private sealed class SyncProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
