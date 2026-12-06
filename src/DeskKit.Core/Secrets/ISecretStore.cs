namespace DeskKit.Core.Secrets;

/// <summary>
/// 保管密碼和 token 的地方。程式只能把密碼放在這裡，不能放進設定檔、log 或例外訊息。
/// 實作要能從多個執行緒呼叫。
/// </summary>
/// <remarks>
/// 保管的地方不能用，或不接受密碼的內容時，實作可以丟這裡沒有列出的例外。要寫在實作的說明，而且例外訊息不能有密碼。
/// </remarks>
public interface ISecretStore
{
    /// <summary>讀出密碼。</summary>
    /// <param name="name">密碼的名稱。</param>
    /// <returns>密碼，沒有這個名稱時是 null。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> 是 null。</exception>
    string? Read(string name);

    /// <summary>存入密碼，已經有同名的就取代。</summary>
    /// <param name="name">密碼的名稱。</param>
    /// <param name="value">密碼。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    void Write(string name, string value);

    /// <summary>刪除密碼。沒有這個名稱時不做任何事。</summary>
    /// <param name="name">密碼的名稱。</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> 是 null。</exception>
    void Delete(string name);

    /// <summary>刪除名稱以 <paramref name="prefix"/> 開頭的全部密碼。一個都沒有時不做任何事。</summary>
    /// <param name="prefix">名稱的開頭。比對大小寫的規則依實作而不同，要寫在實作的說明。</param>
    /// <exception cref="ArgumentNullException"><paramref name="prefix"/> 是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="prefix"/> 是空字串（會刪光全部），或含有 <c>*</c>（Windows 的萬用字元）或 NUL 字元。</exception>
    void DeleteStartingWith(string prefix);
}
