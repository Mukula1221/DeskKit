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
    /// <remarks>
    /// 新產生的金鑰存進去之後會讀回來比對。沒有真的存到的話，用它加密的資料以後全部打不開。
    /// 好幾個程序同時第一次呼叫時，可能有一個會因為比對不一樣而丟例外，再呼叫一次就會拿到存著的那一把。
    /// </remarks>
    /// <param name="secrets">保管密碼的地方。</param>
    /// <param name="name">金鑰在 <paramref name="secrets"/> 裡的名稱。</param>
    /// <returns>32 bytes 的金鑰，每次呼叫回傳新的陣列。</returns>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    /// <exception cref="CryptographicException">
    /// 已經存的內容不是 32 bytes 的 Base64。不會自動換一把新的，因為舊金鑰加密的資料會從此打不開，而且沒有人會發現。
    /// 或是新產生的金鑰存進去之後，讀回來沒有，或不一樣。這時候還沒有東西用過新的金鑰，可以再呼叫一次。
    /// 例外訊息不含金鑰，也不含已存的內容。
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
                var text = Convert.ToBase64String(created);
                secrets.Write(name, text);
                return secrets.Read(name) == text
                    ? created
                    : throw new CryptographicException($"新的金鑰「{name}」沒有真的存進密碼庫，讀回來沒有或不一樣，所以不能用。請再試一次。");
            }

            if (!Convert.TryFromBase64String(stored, new byte[KeySize + 3], out var written) || written != KeySize)
                throw new CryptographicException($"密碼庫裡「{name}」存的金鑰格式不對，必須是 {KeySize} bytes 的 Base64。");

            return Convert.FromBase64String(stored);
        }
    }
}
