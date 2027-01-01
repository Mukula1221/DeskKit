using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace DeskKit.Core.SignIn;

/// <summary>
/// 在這台電腦上開一個暫時的 port，等瀏覽器把登入結果帶回來。只收自己電腦的連線。
/// 別的程式也連得到，所以網址裡的 state 對得上才算數，其他的一律回 404，繼續等。
/// </summary>
internal sealed class RedirectListener : IDisposable
{
    private const int MaxRequestBytes = 16 * 1024;

    // 連上之後不說話的，等這麼久就關掉
    private static readonly TimeSpan RequestPatience = TimeSpan.FromSeconds(10);

    private readonly List<TcpListener> _listeners = [];

    /// <exception cref="SocketException">開不了 port。</exception>
    public RedirectListener()
    {
        var port = Listen(IPAddress.Loopback, 0);

        // 瀏覽器把 localhost 連到 ::1 或 127.0.0.1 都有可能。只開得到一個的話，瀏覽器會自己換另一個
        try
        {
            Listen(IPAddress.IPv6Loopback, port);
        }
        catch (SocketException)
        {
            // 沒有 IPv6，或剛好有別的程式用了同一個 port
        }

        Address = new Uri($"http://localhost:{port}");
    }

    public Uri Address { get; }

    /// <summary>等到 state 對得上的那一次，回傳 query 的內容。這時候瀏覽器已經收到 <paramref name="page"/> 給的網頁了。</summary>
    public async Task<IReadOnlyDictionary<string, string>> WaitAsync(string state, Func<IReadOnlyDictionary<string, string>, string> page, CancellationToken cancel)
    {
        var found = new TaskCompletionSource<IReadOnlyDictionary<string, string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var accepting = _listeners.Select(listener => AcceptAsync(listener, AnswerAsync, stop.Token)).ToList();
        try
        {
            return await found.Task.WaitAsync(cancel).ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(accepting).ConfigureAwait(false);
        }

        async Task AnswerAsync(NetworkStream stream, CancellationToken token)
        {
            var query = Matching(await ReadRequestAsync(stream, token).ConfigureAwait(false), state);
            await stream.WriteAsync(query is null ? NotFound() : Ok(page(query)), token).ConfigureAwait(false);
            if (query is not null) found.TrySetResult(query);
        }
    }

    public void Dispose() => _listeners.ForEach(listener => listener.Dispose());

    private int Listen(IPAddress address, int port)
    {
        var listener = new TcpListener(address, port);

        // Windows 預設讓別的程式搶同一個 port
        if (OperatingSystem.IsWindows()) listener.ExclusiveAddressUse = true;
        try
        {
            listener.Start();
        }
        catch (SocketException)
        {
            listener.Dispose();
            throw;
        }

        _listeners.Add(listener);
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // 每條連線各自處理，佔著不說話的才不會擋到瀏覽器
    private static async Task AcceptAsync(TcpListener listener, Func<NetworkStream, CancellationToken, Task> answer, CancellationToken stop)
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop).ConfigureAwait(false);
            }
            catch (SocketException)
            {
                // 對方連上就斷了
                continue;
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }

            _ = ServeAsync(client, answer, stop);
        }
    }

    private static async Task ServeAsync(TcpClient client, Func<NetworkStream, CancellationToken, Task> answer, CancellationToken stop)
    {
        using var connection = client;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(RequestPatience);
        try
        {
            await answer(client.GetStream(), limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // 對方斷線、不說話，或已經等到要的了。繼續等別的連線
        }
    }

    // 回傳第一行，例如 GET /?code=1 HTTP/1.1。太長或沒有送完是 null
    private static async Task<string?> ReadRequestAsync(NetworkStream stream, CancellationToken token)
    {
        // 讀到標頭結束才回應。還有資料沒讀就關掉的話，瀏覽器會看到連線被重設，不會顯示網頁
        var buffer = new byte[MaxRequestBytes];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), token).ConfigureAwait(false);
            if (read == 0) return null;
            length += read;
            if (buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) < 0) continue;
            return Encoding.ASCII.GetString(buffer, 0, buffer.AsSpan(0, length).IndexOf("\r\n"u8));
        }

        return null;
    }

    private static Dictionary<string, string>? Matching(string? line, string state)
    {
        if (line?.Split(' ') is not ["GET", ['/', '?', .. var text], ['H', 'T', 'T', 'P', '/', ..]]) return null;

        var query = new Dictionary<string, string>();
        foreach (var part in text.Split('&'))
        {
            var equals = part.IndexOf('=');
            if (equals > 0) query.TryAdd(Decode(part[..equals]), Decode(part[(equals + 1)..]));
        }

        var isOurs = query.TryGetValue("state", out var given) && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(state));
        return isOurs && (query.ContainsKey("code") || query.ContainsKey("error")) ? query : null;
    }

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

    private static byte[] Ok(string html) => Response("200 OK", html);

    private static byte[] NotFound() => Response("404 Not Found", "");

    private static byte[] Response(string status, string html)
    {
        var body = Encoding.UTF8.GetBytes(html);

        // 網址裡有登入的代碼，不要留在快取，也不要帶給別的網站
        var head = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\n"
            + "Referrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'\r\nConnection: close\r\n\r\n";
        return [.. Encoding.ASCII.GetBytes(head), .. body];
    }
}
