using System.Buffers.Binary;
using System.IO.Pipes;
using DeskKit.Core.Messaging;

namespace DeskKit.Core.Tests;

public class MessageChannelTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Send_ThenReceive_GivesSameBytes()
    {
        var big = new byte[1024 * 1024];
        new Random(1).NextBytes(big);
        var stream = new MemoryStream();
        var writer = new MessageChannel(stream, 2 * 1024 * 1024);
        await writer.SendAsync(Array.Empty<byte>(), Ct);
        await writer.SendAsync(new byte[] { 1, 2, 3 }, Ct);
        await writer.SendAsync(big, Ct);

        stream.Position = 0;
        var reader = new MessageChannel(stream, 2 * 1024 * 1024);
        Assert.Equal(Array.Empty<byte>(), await reader.ReceiveAsync(Ct));
        Assert.Equal(new byte[] { 1, 2, 3 }, await reader.ReceiveAsync(Ct));
        Assert.Equal(big, await reader.ReceiveAsync(Ct));
        Assert.Null(await reader.ReceiveAsync(Ct));
    }

    [Fact]
    public async Task Receive_AtEndOfStream_ReturnsNull()
    {
        var reader = new MessageChannel(new MemoryStream(), 100);

        Assert.Null(await reader.ReceiveAsync(Ct));
    }

    [Fact]
    public async Task Receive_StreamEndsInsideMessage_Throws()
    {
        var stream = Framed(10, [1, 2, 3]);
        var reader = new MessageChannel(stream, 100);

        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReceiveAsync(Ct));
    }

    [Fact]
    public async Task Receive_StreamEndsInsideLength_Throws()
    {
        var reader = new MessageChannel(new MemoryStream([1, 0]), 100);

        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReceiveAsync(Ct));
    }

    [Fact]
    public async Task Receive_LengthOverLimit_Throws_WithoutReadingBody()
    {
        var stream = Framed(101, new byte[101]);
        var reader = new MessageChannel(stream, 100);

        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReceiveAsync(Ct));
        Assert.Equal(4, stream.Position);
    }

    [Fact]
    public async Task Receive_NegativeLength_Throws()
    {
        var reader = new MessageChannel(Framed(-1, []), 100);

        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReceiveAsync(Ct));
    }

    [Fact]
    public async Task Send_OverLimit_Throws_AndWritesNothing()
    {
        var stream = new MemoryStream();
        var writer = new MessageChannel(stream, 100);

        await Assert.ThrowsAsync<ArgumentException>(() => writer.SendAsync(new byte[101], Ct));
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void Create_LimitBelowOne_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MessageChannel(new MemoryStream(), 0));
    }

    [Fact]
    public async Task Send_FromManyThreads_DoesNotInterleave()
    {
        var stream = new MemoryStream();
        var writer = new MessageChannel(stream, 2000);
        await Task.WhenAll(Enumerable.Range(0, 100).Select(i => Task.Run(() => writer.SendAsync(Enumerable.Repeat((byte)i, 1000).ToArray(), Ct), Ct)));

        stream.Position = 0;
        var reader = new MessageChannel(stream, 2000);
        var seen = new HashSet<byte>();
        for (var i = 0; i < 100; i++)
        {
            var message = await reader.ReceiveAsync(Ct);
            Assert.NotNull(message);
            Assert.Equal(1000, message.Length);
            Assert.All(message, b => Assert.Equal(message[0], b));
            seen.Add(message[0]);
        }

        Assert.Equal(100, seen.Count);
        Assert.Null(await reader.ReceiveAsync(Ct));
    }

    [Fact]
    public async Task OverPipe_BothDirections()
    {
        // macOS 的 named pipe 是暫存資料夾裡的 socket 檔，完整路徑最多 103 字，所以名稱要短
        var name = $"DK.{Guid.NewGuid():N}";
        await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var waiting = server.WaitForConnectionAsync(Ct);
        await client.ConnectAsync(Ct);
        await waiting;

        await using var host = new MessageChannel(server, 100);
        await using var guest = new MessageChannel(client, 100);
        // 沒有緩衝的 pipe 要等對方讀走才寫得完，所以兩邊先開始收
        var toGuest = guest.ReceiveAsync(Ct);
        var toHost = host.ReceiveAsync(Ct);
        await host.SendAsync(new byte[] { 7 }, Ct);
        await guest.SendAsync(new byte[] { 8, 9 }, Ct);

        Assert.Equal(new byte[] { 7 }, await toGuest.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.Equal(new byte[] { 8, 9 }, await toHost.WaitAsync(TimeSpan.FromSeconds(10), Ct));
    }

    private static MemoryStream Framed(int length, byte[] body)
    {
        var bytes = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, length);
        body.CopyTo(bytes, 4);
        return new MemoryStream(bytes);
    }
}
