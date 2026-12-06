using System.Security.Cryptography;
using System.Text;
using DeskKit.Core.Secrets;
using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests;

public sealed class EncryptedFileTests : IDisposable
{
    private const string Purpose = "notes 筆記";

    private static readonly byte[] Content = Encoding.UTF8.GetBytes("secret 內容 12345");

    private readonly TempFolder _dir = new();

    public void Dispose() => _dir.Dispose();

    private static byte[] NewKey() => RandomNumberGenerator.GetBytes(32);

    private string FilePath => _dir.File("data.enc");

    [Fact]
    public void Encrypted_CanBeReadBack()
    {
        var key = NewKey();
        new EncryptedFile(FilePath, Purpose, key).Write(Content);

        Assert.Equal(Content, new EncryptedFile(FilePath, Purpose, key).Read()!);
    }

    [Fact]
    public void Encrypted_EmptyContent_CanBeReadBack()
    {
        var key = NewKey();
        var file = new EncryptedFile(FilePath, Purpose, key);
        file.Write([]);

        Assert.Equal([], file.Read()!);
    }

    [Fact]
    public void Read_WithoutAFile_IsNull()
    {
        Assert.Null(new EncryptedFile(FilePath, Purpose, NewKey()).Read());
    }

    [Fact]
    public void Encrypted_HidesTheContent()
    {
        new EncryptedFile(FilePath, Purpose, NewKey()).Write(Content);

        Assert.True(File.ReadAllBytes(FilePath).AsSpan().IndexOf(Content) < 0);
    }

    [Fact]
    public void Encrypted_SameContentTwice_LooksDifferent()
    {
        var file = new EncryptedFile(FilePath, Purpose, NewKey());

        file.Write(Content);
        var first = File.ReadAllBytes(FilePath);
        file.Write(Content);
        var second = File.ReadAllBytes(FilePath);

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Encrypted_WrongKey_Throws()
    {
        new EncryptedFile(FilePath, Purpose, NewKey()).Write(Content);

        Assert.ThrowsAny<CryptographicException>(() => new EncryptedFile(FilePath, Purpose, NewKey()).Read());
    }

    [Fact]
    public void Encrypted_ChangedByOneByte_Throws()
    {
        var key = NewKey();
        new EncryptedFile(FilePath, Purpose, key).Write(Content);
        var original = File.ReadAllBytes(FilePath);

        for (var i = 0; i < original.Length; i++)
        {
            var changed = (byte[])original.Clone();
            changed[i] ^= 0x01;
            File.WriteAllBytes(FilePath, changed);

            Assert.ThrowsAny<CryptographicException>(() => new EncryptedFile(FilePath, Purpose, key).Read());
        }
    }

    [Fact]
    public void Encrypted_TooShort_Throws()
    {
        File.WriteAllBytes(FilePath, new byte[10]);

        Assert.ThrowsAny<CryptographicException>(() => new EncryptedFile(FilePath, Purpose, NewKey()).Read());
    }

    [Fact]
    public void Encrypted_UnknownVersion_Throws()
    {
        var key = NewKey();
        new EncryptedFile(FilePath, Purpose, key).Write(Content);
        var bytes = File.ReadAllBytes(FilePath);
        bytes[0] = 99;
        File.WriteAllBytes(FilePath, bytes);

        var error = Assert.ThrowsAny<CryptographicException>(() => new EncryptedFile(FilePath, Purpose, key).Read());
        Assert.IsNotType<AuthenticationTagMismatchException>(error);
    }

    // 同一把金鑰的兩個檔案，對調之後都不能讀
    [Theory]
    [InlineData("drafts")]
    [InlineData("notes")]
    [InlineData("notes 筆記 ")]
    [InlineData("NOTES 筆記")]
    [InlineData("\u0001notes 筆記")]
    public void Encrypted_ForAnotherPurpose_CannotBeRead(string other)
    {
        var key = NewKey();
        new EncryptedFile(FilePath, other, key).Write(Content);
        Assert.Equal(Content, new EncryptedFile(FilePath, other, key).Read()!);

        var error = Assert.ThrowsAny<CryptographicException>(() => new EncryptedFile(FilePath, Purpose, key).Read());

        Assert.DoesNotContain("12345", error.ToString());
    }

    // 說明寫了檔案格式，所以照說明自己加密和解密。附加資料少了版本或用途，這裡會失敗
    [Fact]
    public void Format_IsWhatTheDocumentationSays()
    {
        var key = NewKey();
        byte[] boundData = [1, .. Encoding.UTF8.GetBytes(Purpose)];
        using var aes = new AesGcm(key, 16);

        new EncryptedFile(FilePath, Purpose, key).Write(Content);
        var file = File.ReadAllBytes(FilePath);
        var plain = new byte[file.Length - 29];
        Assert.Equal(1, file[0]);
        aes.Decrypt(file.AsSpan(1, 12), file.AsSpan(29), file.AsSpan(13, 16), plain, boundData);
        Assert.Equal(Content, plain);

        var written = new byte[29 + Content.Length];
        written[0] = 1;
        aes.Encrypt(written.AsSpan(1, 12), Content, written.AsSpan(29), written.AsSpan(13, 16), boundData);
        File.WriteAllBytes(FilePath, written);
        Assert.Equal(Content, new EncryptedFile(FilePath, Purpose, key).Read()!);
    }

    [Fact]
    public void Purpose_ThatCannotBeUsed_Throws()
    {
        Assert.Throws<ArgumentNullException>("purpose", () => new EncryptedFile(FilePath, null!, NewKey()));
        Assert.Throws<ArgumentException>("purpose", () => new EncryptedFile(FilePath, "", NewKey()));

        // 壞掉的字元轉成 UTF-8 都會變成同一個，兩個用途就分不出來了
        Assert.Throws<ArgumentException>("purpose", () => new EncryptedFile(FilePath, "a\uD800", NewKey()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(33)]
    public void Key_ThatIsNot32Bytes_Throws(int length)
    {
        Assert.Throws<ArgumentException>(() => new EncryptedFile(FilePath, Purpose, new byte[length]));
    }

    [Fact]
    public void Key_ThatIsNull_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new EncryptedFile(FilePath, Purpose, null!));
    }

    [Fact]
    public void Key_ChangedByTheCallerAfterwards_DoesNotAffectTheFile()
    {
        var key = NewKey();
        var file = new EncryptedFile(FilePath, Purpose, key);
        Array.Clear(key);

        file.Write(Content);

        Assert.Equal(Content, file.Read()!);
    }

    [Fact]
    public async Task ReadingAndWritingAtTheSameTime_NeverFails()
    {
        var key = NewKey();
        var file = new EncryptedFile(FilePath, Purpose, key);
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

    [Fact]
    public void SecretKey_ThatWasNotStored_IsNotUsed()
    {
        var secrets = new FaultyStore(_ => null);

        var error = Assert.ThrowsAny<CryptographicException>(() => SecretKey.GetOrCreate(secrets, "file-key"));

        Assert.Contains("file-key", error.Message);
        Assert.DoesNotContain(secrets.Written!, error.ToString());
    }

    [Fact]
    public void SecretKey_StoredDifferently_IsNotUsed()
    {
        // 例如另一個程式剛好同時存了自己的
        var other = Convert.ToBase64String(NewKey());
        var secrets = new FaultyStore(_ => other);

        var error = Assert.ThrowsAny<CryptographicException>(() => SecretKey.GetOrCreate(secrets, "file-key"));

        Assert.DoesNotContain(secrets.Written!, error.ToString());
        Assert.DoesNotContain(other, error.ToString());

        // 再呼叫一次就拿到存著的那一把
        Assert.Equal(Convert.FromBase64String(other), SecretKey.GetOrCreate(secrets, "file-key"));
    }

    [Fact]
    public void SecretKey_IsReadBackOnlyOnce()
    {
        var secrets = new FaultyStore(value => value);

        SecretKey.GetOrCreate(secrets, "file-key");
        Assert.Equal(2, secrets.Reads);
        SecretKey.GetOrCreate(secrets, "file-key");
        Assert.Equal(3, secrets.Reads);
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

    /// <summary>說有存，但是存進去的東西由 <paramref name="store"/> 決定，null 是沒有存進去。Windows 認證管理員偶爾會這樣。</summary>
    private sealed class FaultyStore(Func<string, string?> store) : ISecretStore
    {
        private string? _stored;

        public string? Written { get; private set; }

        public int Reads { get; private set; }

        public string? Read(string name)
        {
            Reads++;
            return _stored;
        }

        public void Write(string name, string value) => _stored = store(Written = value);

        public void Delete(string name) => _stored = null;

        public void DeleteStartingWith(string prefix) => _stored = null;
    }
}
