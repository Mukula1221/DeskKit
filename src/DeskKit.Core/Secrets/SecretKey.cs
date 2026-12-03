using System.Security.Cryptography;

namespace DeskKit.Core.Secrets;

/// <summary>管理加密檔案用的金鑰，金鑰本身存在 <see cref="ISecretStore"/> 裡。</summary>
public static class SecretKey
{
    private const int KeySize = 32;

    // 兩個執行緒同時第一次呼叫時，只能有一把金鑰被存下來
    private static readonly object Gate = new();

    /// <summary>
    /// 從 <paramref name="secrets"/> 讀出金鑰，沒有就產生 32 bytes 的亂數存進去。金鑰以 Base64 文字保存。
    /// 同一個程序裡可以從多個執行緒呼叫。
    /// </summary>
    /// <param name="secrets">保管密碼的地方。</param>
    /// <param name="name">金鑰在 <paramref name="secrets"/> 裡的名稱。</param>
    /// <returns>32 bytes 的金鑰，每次呼叫回傳新的陣列。</returns>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    /// <exception cref="CryptographicException">
    /// 已經存的內容不是 32 bytes 的 Base64。不會自動換一把新的，因為舊金鑰加密的資料會從此打不開，而且沒有人會發現。
    /// 例外訊息不含已存的內容。
    /// </exception>
    public static byte[] GetOrCreate(ISecretStore secrets, string name)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(name);

        lock (Gate)
        {
            var stored = secrets.Read(name);
            if (stored is null)
            {
                var created = RandomNumberGenerator.GetBytes(KeySize);
                secrets.Write(name, Convert.ToBase64String(created));
                return created;
            }

            if (!Convert.TryFromBase64String(stored, new byte[KeySize + 3], out var written) || written != KeySize)
                throw new CryptographicException($"密碼庫裡「{name}」存的金鑰格式不對，必須是 {KeySize} bytes 的 Base64。");

            return Convert.FromBase64String(stored);
        }
    }
}
