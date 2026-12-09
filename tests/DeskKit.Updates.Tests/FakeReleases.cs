using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace DeskKit.Updates.Tests;

/// <summary>假的 GitHub Releases：發布簽過章的索引和檔案，記下每一個請求。</summary>
/// <remarks>Downloader 會 Dispose 給它的 handler，所以這裡不在 Dispose 收掉金鑰，同一份可以給好幾個 Downloader 用。</remarks>
internal sealed class FakeReleases : HttpMessageHandler
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly ConcurrentDictionary<string, Func<HttpResponseMessage>> _responses = new();
    private readonly ConcurrentQueue<Uri> _requests = new();
    private readonly ConcurrentQueue<string> _userAgents = new();

    public ReadOnlyMemory<byte>[] Keys => [_key.ExportSubjectPublicKeyInfo()];

    public IReadOnlyList<Uri> Requests => [.. _requests];

    public IReadOnlyList<string> UserAgents => [.. _userAgents];

    /// <summary>設了之後，每個請求都要等這個完成才回應。</summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>取消也繼續等 <see cref="Hold"/>，像是取消之前就已經下載完、取消來不及了。</summary>
    public bool HoldIgnoresCancel { get; set; }

    public byte[] Sign(byte[] json) =>
        Encoding.ASCII.GetBytes(Convert.ToBase64String(_key.SignData(json, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)));

    public void Serve(Uri address, byte[] content) => _responses[address.AbsoluteUri] = () => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(content),
    };

    public void Fail(Uri address, HttpStatusCode status) => _responses[address.AbsoluteUri] = () => new HttpResponseMessage(status);

    public void Throw(Uri address, Exception error) => _responses[address.AbsoluteUri] = () => throw error;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _userAgents.Enqueue(request.Headers.UserAgent.ToString());
        _requests.Enqueue(request.RequestUri!);
        if (Hold is { } hold) await (HoldIgnoresCancel ? hold.Task : hold.Task.WaitAsync(cancellationToken));
        return _responses.TryGetValue(request.RequestUri!.AbsoluteUri, out var respond) ? respond() : new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}
