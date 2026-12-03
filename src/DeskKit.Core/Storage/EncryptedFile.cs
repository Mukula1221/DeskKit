using System.Security.Cryptography;

namespace DeskKit.Core.Storage;

/// <summary>
/// 加密存放內容的檔案，用 AES-GCM。內容被改過、金鑰不對，讀的時候都會丟例外，不會回傳錯的內容。
/// 檔案格式：1 byte 格式版本、12 bytes nonce、16 bytes 驗證碼、密文。格式版本也會一起驗證。
/// 可以從多個執行緒使用。
/// </summary>
public sealed class EncryptedFile
{
    private const byte FormatVersion = 1;
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 1 + NonceSize + TagSize;

    private readonly string _path;
    private readonly byte[] _key;

    /// <summary>建立一個加密檔案的存取物件，不會讀寫檔案。</summary>
    /// <param name="path">檔案路徑。</param>
    /// <param name="key">金鑰，剛好 32 bytes。會複製一份，之後改動傳進來的陣列不影響這個物件。可以用 <see cref="Secrets.SecretKey.GetOrCreate"/> 取得。</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> 或 <paramref name="key"/> 是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> 是空字串，或 <paramref name="key"/> 不是 32 bytes。</exception>
    public EncryptedFile(string path, byte[] key)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != KeySize)
            throw new ArgumentException($"金鑰必須是 {KeySize} bytes。", nameof(key));

        _path = path;
        _key = (byte[])key.Clone();
    }

    /// <summary>讀出並解密檔案內容。</summary>
    /// <returns>解密後的內容。檔案不存在時是 null。</returns>
    /// <exception cref="CryptographicException">
    /// 檔案太短、格式版本不認得、內容被改過，或金鑰不對。例外訊息不含檔案內容。
    /// </exception>
    /// <exception cref="IOException">讀檔失敗。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限讀取。</exception>
    public byte[]? Read()
    {
        byte[] file;
        try
        {
            file = File.ReadAllBytes(_path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        if (file.Length < HeaderSize)
            throw new CryptographicException("加密檔案太短，內容不完整。");
        if (file[0] != FormatVersion)
            throw new CryptographicException($"不認得的加密檔案格式版本：{file[0]}。");

        var nonce = file.AsSpan(1, NonceSize);
        var tag = file.AsSpan(1 + NonceSize, TagSize);
        var cipher = file.AsSpan(HeaderSize);
        var plain = new byte[cipher.Length];

        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain, [FormatVersion]);
        return plain;
    }

    /// <summary>加密後整份寫進檔案，取代原本的內容。每次寫入都換新的 nonce。</summary>
    /// <param name="content">要保存的內容。</param>
    /// <exception cref="IOException">寫檔失敗，舊檔案不變。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限寫入。</exception>
    public void Write(ReadOnlySpan<byte> content)
    {
        var file = new byte[HeaderSize + content.Length];
        file[0] = FormatVersion;
        var nonce = file.AsSpan(1, NonceSize);
        var tag = file.AsSpan(1 + NonceSize, TagSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_key, TagSize);
        // 格式版本當作附加資料綁在密文上，改掉版本號也解不開
        aes.Encrypt(nonce, content, file.AsSpan(HeaderSize), tag, [FormatVersion]);

        AtomicFile.Write(_path, file);
    }
}
