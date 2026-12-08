using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Security.Cryptography;

namespace DeskKit.Core.Updates;

/// <summary>
/// 下載更新用的檔案：只走 https，自己跟轉址（最多 5 次，每一次都要是 https），有大小上限、整次的時間上限和「太久沒有資料」的上限。
/// 下載到檔案時寫到 <c>{path}.part</c>，一邊寫一邊算 SHA-256，大小和雜湊都對了才改名。中斷後可以續傳。
/// </summary>
/// <remarks>
/// 不帶任何帳密，所以跟著轉址到別的主機不會洩漏東西。檔案是不是自己發的要另外驗，例如用 <see cref="SignatureCheck"/>。
/// 時間都透過建構時給的 <see cref="TimeProvider"/>。可以從多個執行緒同時呼叫，但同一個 <c>path</c> 同時只能有一個下載。
/// 失敗丟 <see cref="DownloadException"/>，呼叫的人取消時丟 <see cref="OperationCanceledException"/>，寫檔失敗丟原本的 <see cref="IOException"/>。
/// </remarks>
public sealed class Downloader : IDisposable
{
    private const int MaxRedirects = 5;
    private const int BufferSize = 81920;
    private const string PartSuffix = ".part";
    private const string ETagSuffix = ".part.etag";

    private readonly HttpClient _client;
    private readonly TimeProvider _time;

    /// <summary>建立下載元件。</summary>
    /// <param name="time">逾時用的時間。</param>
    /// <param name="userAgent">送給伺服器的 User-Agent，例如 <c>MyApp/1.2.0</c>。不要放個人資料。</param>
    /// <param name="handler">
    /// 送出請求的 handler，測試時換掉網路用。一定要關掉自動轉址，轉址由這裡自己跟。null 的話用關掉自動轉址的 <see cref="SocketsHttpHandler"/>，proxy 照系統設定。
    /// 交給這個物件後由它 Dispose。
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="time"/> 或 <paramref name="userAgent"/> 是 null。</exception>
    public Downloader(TimeProvider time, string userAgent, HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(userAgent);
        _time = time;
        _client = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false }, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
    }

    /// <summary>超過這麼久沒收到任何資料就停，丟 <see cref="NetworkProblem.Stalled"/>。預設 30 秒，等回應的時候也算。</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>整份下載到記憶體，給小檔案用，例如更新清單。</summary>
    /// <param name="address">https 網址。</param>
    /// <param name="maxBytes">最多收這麼多 bytes，超過丟 <see cref="DownloadFailure.TooLarge"/>。</param>
    /// <param name="timeout">整次的時間上限。</param>
    /// <param name="cancel">取消。</param>
    /// <returns>收到的內容。</returns>
    /// <exception cref="DownloadException">下載失敗。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancel"/> 取消了。</exception>
    public async Task<byte[]> GetBytesAsync(Uri address, int maxBytes, TimeSpan timeout, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);

        using var limits = new Limits(_time, timeout, StallTimeout, cancel);
        using var response = await SendAsync(address, _ => { }, limits).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw HttpError(response.StatusCode);
        if (response.Content.Headers.ContentLength > maxBytes) throw TooLarge(maxBytes);

        using var body = await Network(() => response.Content.ReadAsStreamAsync(limits.Token), limits).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[BufferSize];
        while (await ReadAsync(body, buffer, limits).ConfigureAwait(false) is var read and > 0)
        {
            if (memory.Length + read > maxBytes) throw TooLarge(maxBytes);
            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();
    }

    /// <summary>
    /// 下載到 <paramref name="path"/>。先寫到 <c>{path}.part</c>，大小和 SHA-256 都對了才改名成 <paramref name="path"/>，已經有的會被換掉。
    /// 有上次留下的 <c>.part</c> 和伺服器給的 ETag 時，用 <c>Range</c> 和 <c>If-Range</c> 接著下載，伺服器不接受就從頭來。
    /// 網路失敗和取消時留著 <c>.part</c>，下次接著下載。太大或雜湊不對時刪掉。
    /// </summary>
    /// <param name="address">https 網址。</param>
    /// <param name="path">下載好的檔案放哪裡，資料夾要已經存在。</param>
    /// <param name="size">預期的大小，也是上限。</param>
    /// <param name="sha256">預期的 SHA-256，32 bytes。</param>
    /// <param name="timeout">整次的時間上限。</param>
    /// <param name="progress">收到多少 bytes，包含續傳前已經有的。數字只會變大，最後等於 <paramref name="size"/>。</param>
    /// <param name="cancel">取消。</param>
    /// <returns>改名好時完成的 task。</returns>
    /// <exception cref="DownloadException">下載失敗。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancel"/> 取消了。</exception>
    /// <exception cref="IOException">寫不進硬碟。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限寫進硬碟。</exception>
    public async Task DownloadFileAsync(
        Uri address, string path, long size, ReadOnlyMemory<byte> sha256, TimeSpan timeout, IProgress<long>? progress = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        if (sha256.Length != SHA256.HashSizeInBytes) throw new ArgumentException("SHA-256 要是 32 bytes。", nameof(sha256));

        var part = path + PartSuffix;
        var etagFile = path + ETagSuffix;
        using var limits = new Limits(_time, timeout, StallTimeout, cancel);

        // 續傳被拒絕（416）時從頭再要一次
        for (var attempt = 0; ; attempt++)
        {
            var (resumeFrom, etag) = Resumable(part, etagFile, size);
            using var response = await SendAsync(
                address,
                request =>
                {
                    if (resumeFrom == 0) return;
                    request.Headers.Range = new RangeHeaderValue(resumeFrom, null);
                    request.Headers.IfRange = new RangeConditionHeaderValue(etag!);
                },
                limits).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && resumeFrom > 0 && attempt == 0)
            {
                Discard(part, etagFile);
                continue;
            }

            if (!response.IsSuccessStatusCode) throw HttpError(response.StatusCode);

            var resumed = response.StatusCode == HttpStatusCode.PartialContent && resumeFrom > 0 && response.Content.Headers.ContentRange?.From == resumeFrom;
            var start = resumed ? resumeFrom : 0;
            if (response.Content.Headers.ContentLength is { } length && start + length != size)
            {
                Discard(part, etagFile);
                throw start + length > size ? TooLarge(size) : new DownloadException(DownloadFailure.HashMismatch, $"大小不對：預期 {size}，伺服器說 {start + length}。");
            }

            await WriteAsync(response, part, etagFile, start, size, sha256, progress, limits).ConfigureAwait(false);
            File.Move(part, path, overwrite: true);
            File.Delete(etagFile);
            return;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();

    private static (long From, EntityTagHeaderValue? ETag) Resumable(string part, string etagFile, long size)
    {
        if (!File.Exists(part)) return (0, null);

        var length = new FileInfo(part).Length;
        EntityTagHeaderValue? etag = null;
        if (File.Exists(etagFile) && EntityTagHeaderValue.TryParse(File.ReadAllText(etagFile), out var parsed) && !parsed.IsWeak) etag = parsed;
        if (etag is null || length == 0 || length >= size)
        {
            Discard(part, etagFile);
            return (0, null);
        }

        return (length, etag);
    }

    private static async Task WriteAsync(
        HttpResponseMessage response, string part, string etagFile, long start, long size, ReadOnlyMemory<byte> sha256, IProgress<long>? progress, Limits limits)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var file = new FileStream(part, start > 0 ? FileMode.Open : FileMode.Create, FileAccess.ReadWrite, FileShare.None, BufferSize, useAsync: true))
        {
            var buffer = new byte[BufferSize];
            if (start > 0)
            {
                while (await file.ReadAsync(buffer, limits.Token).ConfigureAwait(false) is var old and > 0)
                    hash.AppendData(buffer, 0, old);
                file.SetLength(start);
                file.Position = start;
            }
            else
            {
                // 伺服器沒給強的 ETag 就不能確定下次接著的是同一份
                if (response.Headers.ETag is { IsWeak: false } etag) File.WriteAllText(etagFile, etag.ToString());
                else File.Delete(etagFile);
            }

            var written = start;
            progress?.Report(written);
            using var body = await Network(() => response.Content.ReadAsStreamAsync(limits.Token), limits).ConfigureAwait(false);
            while (await ReadAsync(body, buffer, limits).ConfigureAwait(false) is var read and > 0)
            {
                if (written + read > size)
                {
                    await file.DisposeAsync().ConfigureAwait(false);
                    Discard(part, etagFile);
                    throw TooLarge(size);
                }

                await file.WriteAsync(buffer.AsMemory(0, read), limits.Token).ConfigureAwait(false);
                hash.AppendData(buffer, 0, read);
                written += read;
                progress?.Report(written);
            }

            await file.FlushAsync(limits.Token).ConfigureAwait(false);
            if (written == size && hash.GetHashAndReset().AsSpan().SequenceEqual(sha256.Span)) return;
        }

        Discard(part, etagFile);
        throw new DownloadException(DownloadFailure.HashMismatch, "下載的檔案大小或 SHA-256 不對。");
    }

    private static void Discard(string part, string etagFile)
    {
        File.Delete(part);
        File.Delete(etagFile);
    }

    private async Task<HttpResponseMessage> SendAsync(Uri address, Action<HttpRequestMessage> prepare, Limits limits)
    {
        for (var redirects = 0; ; redirects++)
        {
            if (address.Scheme != Uri.UriSchemeHttps)
                throw new DownloadException(DownloadFailure.UnsafeAddress, $"不是 https 的網址：{address.GetLeftPart(UriPartial.Path)}");

            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            prepare(request);
            var response = await Network(() => _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limits.Token), limits).ConfigureAwait(false);
            limits.GotData();
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) return response;

            var status = response.StatusCode;
            var location = response.Headers.Location;
            response.Dispose();
            if (location is null) throw HttpError(status);
            if (redirects == MaxRedirects) throw new DownloadException(DownloadFailure.Http, $"轉址超過 {MaxRedirects} 次。", (int)status);
            address = location.IsAbsoluteUri ? location : new Uri(address, location);
        }
    }

    private static async Task<int> ReadAsync(Stream body, byte[] buffer, Limits limits)
    {
        var read = await Network(() => body.ReadAsync(buffer, limits.Token).AsTask(), limits).ConfigureAwait(false);
        limits.GotData();
        return read;
    }

    // 只包網路的動作，寫檔的 IOException 照原樣往上丟
    private static async Task<T> Network<T>(Func<Task<T>> action, Limits limits)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!limits.IsCancelledByCaller)
        {
            throw limits.IsTimedOut
                ? new DownloadException(DownloadFailure.Network, "整次下載超過時間。", network: NetworkProblem.TimedOut, innerException: ex)
                : new DownloadException(DownloadFailure.Network, "太久沒有收到資料。", network: NetworkProblem.Stalled, innerException: ex);
        }
        catch (HttpRequestException ex) when (ex.InnerException is AuthenticationException)
        {
            throw new DownloadException(DownloadFailure.Certificate, "伺服器的憑證驗證不過。", innerException: ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new DownloadException(DownloadFailure.Network, $"連不上：{ex.Message}", network: NetworkProblem.Unreachable, innerException: ex);
        }
    }

    private static DownloadException HttpError(HttpStatusCode status) =>
        new(DownloadFailure.Http, $"伺服器回應 {(int)status}。", (int)status);

    private static DownloadException TooLarge(long limit) =>
        new(DownloadFailure.TooLarge, $"超過 {limit} bytes。");

    private sealed class Limits : IDisposable
    {
        private readonly CancellationToken _caller;
        private readonly CancellationTokenSource _whole;
        private readonly CancellationTokenSource _stall;
        private readonly CancellationTokenSource _linked;
        private readonly TimeSpan _stallTimeout;

        public Limits(TimeProvider time, TimeSpan timeout, TimeSpan stallTimeout, CancellationToken caller)
        {
            _caller = caller;
            _stallTimeout = stallTimeout;
            _whole = new CancellationTokenSource(timeout, time);
            _stall = new CancellationTokenSource(stallTimeout, time);
            _linked = CancellationTokenSource.CreateLinkedTokenSource(caller, _whole.Token, _stall.Token);
        }

        public CancellationToken Token => _linked.Token;

        public bool IsCancelledByCaller => _caller.IsCancellationRequested;

        public bool IsTimedOut => _whole.IsCancellationRequested;

        public void GotData()
        {
            if (!_stall.IsCancellationRequested) _stall.CancelAfter(_stallTimeout);
        }

        public void Dispose()
        {
            _linked.Dispose();
            _stall.Dispose();
            _whole.Dispose();
        }
    }
}
