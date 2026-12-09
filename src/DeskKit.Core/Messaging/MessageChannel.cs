using System.Buffers.Binary;

namespace DeskKit.Core.Messaging;

/// <summary>
/// 在一條資料流上收送一則則訊息，例如兩支程式之間的 named pipe。每則前面帶 4 個 byte 的長度（little-endian），內容由呼叫的人決定。
/// </summary>
/// <remarks>
/// <para>送可以從多個執行緒同時呼叫，一則一則寫，不會交錯。收同一時間只能一個人呼叫。</para>
/// <para>對方可能不可信：長度超過上限時不讀內容就丟例外，不會為了一則假的長度配置記憶體。</para>
/// </remarks>
public sealed class MessageChannel : IAsyncDisposable
{
    private const int HeaderBytes = 4;

    private readonly Stream _stream;
    private readonly SemaphoreSlim _sending = new(1, 1);

    /// <summary>包住一條資料流。</summary>
    /// <param name="stream">要收送的資料流。<see cref="DisposeAsync"/> 時一起關掉。</param>
    /// <param name="maxMessageBytes">一則內容最多幾個 byte，不含長度。收和送都檢查。</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> 是 null。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxMessageBytes"/> 小於 1。</exception>
    public MessageChannel(Stream stream, int maxMessageBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxMessageBytes, 1);

        _stream = stream;
        MaxMessageBytes = maxMessageBytes;
    }

    /// <summary>一則內容最多幾個 byte。</summary>
    public int MaxMessageBytes { get; }

    /// <summary>送出一則。寫完長度和內容才 flush。</summary>
    /// <exception cref="ArgumentException">內容超過 <see cref="MaxMessageBytes"/>，這時什麼都沒寫。</exception>
    /// <exception cref="IOException">寫不進去，例如對方已經關掉。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> 取消了。寫到一半被取消的話，資料流已經不能再用。</exception>
    public async Task SendAsync(ReadOnlyMemory<byte> message, CancellationToken ct)
    {
        if (message.Length > MaxMessageBytes)
            throw new ArgumentException($"訊息有 {message.Length} 個 byte，超過上限 {MaxMessageBytes}。", nameof(message));

        var header = new byte[HeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, message.Length);

        await _sending.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _stream.WriteAsync(header, ct).ConfigureAwait(false);
            await _stream.WriteAsync(message, ct).ConfigureAwait(false);
            await _stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _sending.Release();
        }
    }

    /// <summary>收下一則。</summary>
    /// <returns>收到的內容。對方剛好在兩則之間關掉資料流時是 null。</returns>
    /// <exception cref="InvalidDataException">長度超過上限或是負的，或資料流在一則的中間結束。之後不能再收。</exception>
    /// <exception cref="IOException">讀不到。</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> 取消了。</exception>
    public async Task<byte[]?> ReceiveAsync(CancellationToken ct)
    {
        var header = new byte[HeaderBytes];
        var read = await _stream.ReadAtLeastAsync(header, HeaderBytes, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        if (read == 0) return null;
        if (read < HeaderBytes) throw new InvalidDataException("資料流在訊息的長度中間結束。");

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 0 || length > MaxMessageBytes)
            throw new InvalidDataException($"訊息的長度是 {length}，上限是 {MaxMessageBytes}。");

        var message = new byte[length];
        try
        {
            await _stream.ReadExactlyAsync(message, ct).ConfigureAwait(false);
        }
        catch (EndOfStreamException e)
        {
            throw new InvalidDataException("資料流在訊息的中間結束。", e);
        }

        return message;
    }

    /// <summary>關掉資料流。</summary>
    public async ValueTask DisposeAsync()
    {
        await _stream.DisposeAsync().ConfigureAwait(false);
        _sending.Dispose();
    }
}
