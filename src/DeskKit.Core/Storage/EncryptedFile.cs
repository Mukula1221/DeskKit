using System.Security.Cryptography;
using System.Text;

namespace DeskKit.Core.Storage;

/// <summary>
/// 加密存放內容的檔案，用 AES-GCM。內容被改過、金鑰不對、拿別的用途的檔案來頂替，讀的時候都會丟例外，不會回傳錯的內容。
/// 可以從多個執行緒使用。
/// </summary>
/// <remarks>
/// <para>
/// <b>擋不住的：</b>把同一個檔案換回以前的版本。以前的版本也是真的，讀得出來。內容不能被換回去的話，程式要自己在別的地方記住版本。
/// </para>
/// <para>
/// 檔案格式：1 byte 格式版本（現在是 1）、12 bytes nonce、16 bytes 驗證碼、密文。
/// 附加資料（associated data，一起驗證但是不放進檔案）是 1 byte 格式版本，後面接用途的 UTF-8。
/// </para>
/// </remarks>
public sealed class EncryptedFile
{
    private const byte FormatVersion = 1;
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 1 + NonceSize + TagSize;

    // 落單的 surrogate 要丟例外。換成 U+FFFD 的話，兩個不同的用途會變成一樣
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string _path;
    private readonly byte[] _key;
    private readonly byte[] _boundData;

    /// <summary>建立一個加密檔案的存取物件，不會讀寫檔案。</summary>
    /// <param name="path">檔案路徑。</param>
    /// <param name="purpose">
    /// 這個檔案放什麼、是誰的，由程式決定的短名稱，例如 <c>notes</c> 或 <c>messages/work</c>。每個檔案用不一樣的。
    /// 兩個檔案用同一把金鑰時，有人把檔案對調，讀的時候才會發現。用途不是祕密，不會放進檔案，之後也不能改，不然舊檔案讀不出來。
    /// </param>
    /// <param name="key">金鑰，剛好 32 bytes。會複製一份，之後改動傳進來的陣列不影響這個物件。可以用 <see cref="Secrets.SecretKey.GetOrCreate"/> 取得。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="path"/> 或 <paramref name="purpose"/> 是空字串，<paramref name="purpose"/> 有落單的 surrogate，
    /// 或 <paramref name="key"/> 不是 32 bytes。
    /// </exception>
    public EncryptedFile(string path, string purpose, byte[] key)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentException.ThrowIfNullOrEmpty(purpose);
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != KeySize)
            throw new ArgumentException($"金鑰必須是 {KeySize} bytes。", nameof(key));

        _path = path;
        _key = (byte[])key.Clone();
        try
        {
            // 版本固定是 1 byte，後面全部是用途，所以不同的版本和用途不會湊出一樣的資料
            _boundData = [FormatVersion, .. Utf8.GetBytes(purpose)];
        }
        catch (EncoderFallbackException ex)
        {
            throw new ArgumentException("用途裡有落單的 surrogate，不是正確的文字。", nameof(purpose), ex);
        }
    }

    /// <summary>讀出並解密檔案內容。</summary>
    /// <returns>解密後的內容。檔案不存在時是 null。</returns>
    /// <exception cref="CryptographicException">
    /// 檔案太短、格式版本不認得、內容被改過、金鑰不對，或檔案是用別的用途寫的。例外訊息不含檔案內容。
    /// </exception>
    /// <exception cref="IOException">讀檔失敗。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限讀取。</exception>
    public byte[]? Read()
    {
        var file = AtomicFile.ReadAllBytes(_path);
        if (file is null) return null;

        if (file.Length < HeaderSize)
            throw new CryptographicException("加密檔案太短，內容不完整。");
        if (file[0] != FormatVersion)
            throw new CryptographicException($"不認得的加密檔案格式版本：{file[0]}。");

        var nonce = file.AsSpan(1, NonceSize);
        var tag = file.AsSpan(1 + NonceSize, TagSize);
        var cipher = file.AsSpan(HeaderSize);
        var plain = new byte[cipher.Length];

        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain, _boundData);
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
        aes.Encrypt(nonce, content, file.AsSpan(HeaderSize), tag, _boundData);

        AtomicFile.Write(_path, file);
    }
}
