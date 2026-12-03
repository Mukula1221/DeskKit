using System.Security.Cryptography;
using System.Text;
using DeskKit.Core.Secrets;
using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests;

public sealed class EncryptedFileTests : IDisposable
{
    private static readonly byte[] Content = Encoding.UTF8.GetBytes("secret 內容 12345");

    private readonly TempFolder _dir = new();

    public void Dispose() => _dir.Dispose();

    private static byte[] NewKey() => RandomNumberGenerator.GetBytes(32);

    private string FilePath => _dir.File("data.enc");

    [Fact]
    public void Encrypted_CanBeReadBack()
    {
        var key = NewKey();
        new EncryptedFile(FilePath, key).Write(Content);

        Assert.Equal(Content, new EncryptedFile(FilePath, key).Read()!);
    }

    [Fact]
    public void Encrypted_EmptyContent_CanBeReadBack()
    {
        var key = NewKey();
        var file = new EncryptedFile(FilePath, key);
        file.Write([]);

        Assert.Equal([], file.Read()!);
    }

    [Fact]
    public void Read_WithoutAFile_IsNull()
    {
        Assert.Null(new EncryptedFile(FilePath, NewKey()).Read());
    }

    [Fact]
    public void Encrypted_HidesTheContent()
    {
        new EncryptedFile(FilePath, NewKey()).Write(Content);

        Assert.True(File.ReadAllBytes(FilePath).AsSpan().IndexOf(Content) < 0);
    }

    [Fact]
    public void Encrypted_SameContentTwice_LooksDifferent()
    {
        var file = new EncryptedFile(FilePath, NewKey());

        file.Write(Content);
        var first = File.ReadAllBytes(FilePath);
        file.Write(Content);
        var second = File.ReadAllBytes(FilePath);

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Encrypted_WrongKey_Throws()
    {
        new EncryptedFile(FilePath, NewKey()).Write(Content);

        Assert.ThrowsAny<CryptographicException>(() => new EncryptedFile(FilePath, NewKey()).Read());
    }

    [Fact]
    public void Encrypted_ChangedByOneByte_Throws()
    {
        var key = NewKey();
        new EncryptedFile(FilePath, key).Write(Content);
        var original = File.ReadAllBytes(FilePath);

        for (var i = 0; i < original.Length; i++)
        {
            var changed = (byte[])original.Clone();
            changed[i] ^= 0x01;
            File.WriteAllBytes(FilePath, changed);

            Assert.ThrowsAny<CryptographicException>(() => new EncryptedFile(FilePath, key).Read());
        }
    }

    [Fact]
    public void Encrypted_TooShort_Throws()
    {
        File.WriteAllBytes(FilePath, new byte[10]);

        Assert.ThrowsAny<CryptographicException>(() => new EncryptedFile(FilePath, NewKey()).Read());
    }

    [Fact]
    public void Encrypted_UnknownVersion_Throws()
    {
        var key = NewKey();
        new EncryptedFile(FilePath, key).Write(Content);
        var bytes = File.ReadAllBytes(FilePath);
        bytes[0] = 99;
        File.WriteAllBytes(FilePath, bytes);

        var error = Assert.ThrowsAny<CryptographicException>(() => new EncryptedFile(FilePath, key).Read());
        Assert.IsNotType<AuthenticationTagMismatchException>(error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(33)]
    public void Key_ThatIsNot32Bytes_Throws(int length)
    {
        Assert.Throws<ArgumentException>(() => new EncryptedFile(FilePath, new byte[length]));
    }

    [Fact]
    public void Key_ThatIsNull_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new EncryptedFile(FilePath, null!));
    }

    [Fact]
    public void Key_ChangedByTheCallerAfterwards_DoesNotAffectTheFile()
    {
        var key = NewKey();
        var file = new EncryptedFile(FilePath, key);
        Array.Clear(key);

        file.Write(Content);

        Assert.Equal(Content, file.Read()!);
    }

    [Fact]
    public async Task ReadingAndWritingAtTheSameTime_NeverFails()
    {
        var key = NewKey();
        var file = new EncryptedFile(FilePath, key);
        byte[] a = [.. Enumerable.Repeat((byte)'a', 20_000)];
        byte[] b = [.. Enumerable.Repeat((byte)'b', 30_000)];
        file.Write(a);
        using var stop = new ManualResetEventSlim();

        var readers = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            while (!stop.IsSet)
            {
                var read = file.Read()!;
                Assert.True(read.SequenceEqual(a) || read.SequenceEqual(b));
            }
        })).ToArray();
        var writer = Task.Run(() =>
        {
            for (var i = 0; i < 300; i++) file.Write(i % 2 == 0 ? b : a);
        }, TestContext.Current.CancellationToken);

        await writer;
        stop.Set();
        await Task.WhenAll(readers);
    }

    [Fact]
    public void SecretKey_IsCreatedOnce()
    {
        var secrets = new MemorySecretStore();

        var first = SecretKey.GetOrCreate(secrets, "file-key");
        var second = SecretKey.GetOrCreate(secrets, "file-key");

        Assert.Equal(32, first.Length);
        Assert.Equal(first, second);
        Assert.NotEqual(first, SecretKey.GetOrCreate(secrets, "other-key"));
    }

    [Fact]
    public async Task SecretKey_CreatedFromManyThreads_IsTheSameKey()
    {
        var secrets = new MemorySecretStore();

        var keys = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() => Convert.ToBase64String(SecretKey.GetOrCreate(secrets, "file-key")))));

        Assert.Single(keys.Distinct());
    }

    [Theory]
    [InlineData("not base64 !!!")]
    [InlineData("AAAA")]
    [InlineData("")]
    public void SecretKey_StoredTextThatIsNotAValidKey_ThrowsWithoutShowingTheText(string stored)
    {
        var secrets = new MemorySecretStore();
        secrets.Write("file-key", stored);

        var error = Assert.ThrowsAny<CryptographicException>(() => SecretKey.GetOrCreate(secrets, "file-key"));

        if (stored.Length > 0) Assert.DoesNotContain(stored, error.ToString());
        Assert.Equal(stored, secrets.Read("file-key"));
    }
}
