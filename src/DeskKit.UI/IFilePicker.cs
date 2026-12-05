namespace DeskKit.UI;

/// <summary>讓使用者選一個檔案，讀出裡面的文字或 byte，或寫入文字。分成介面，畫面的測試才不用真的打開選擇檔案的視窗。</summary>
/// <remarks>只能在畫面執行緒（UI thread）上呼叫。</remarks>
public interface IFilePicker
{
    /// <summary>請使用者選一個檔案，讀出全部的文字。檔案的內容是別人給的，使用前要自己檢查。</summary>
    /// <returns>檔案的文字，使用者取消時是 null。</returns>
    /// <exception cref="InvalidDataException">檔案太大，或不是 UTF-8 的文字檔。訊息可以直接給使用者看。</exception>
    /// <exception cref="IOException">讀不到檔案。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限讀取。</exception>
    Task<string?> ReadTextAsync();

    /// <summary>請使用者選一個檔案，讀出全部的內容。</summary>
    /// <returns>檔案的內容，使用者取消時是 null。</returns>
    /// <exception cref="InvalidDataException">檔案太大。訊息可以直接給使用者看。</exception>
    /// <exception cref="IOException">讀不到檔案。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限讀取。</exception>
    Task<byte[]?> ReadBytesAsync();

    /// <summary>請使用者選要存在哪裡，把文字用 UTF-8 寫進去。檔案原本的內容會全部換掉。</summary>
    /// <param name="suggestedName">建議的檔名，不用加副檔名。</param>
    /// <param name="text">要寫入的文字。</param>
    /// <returns>寫好是 true，使用者取消時是 false。</returns>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> 有壞掉的字元，不能存成 UTF-8。不會動到任何檔案。</exception>
    /// <exception cref="IOException">寫不進檔案，檔案的內容可能不完整。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限寫入。</exception>
    Task<bool> WriteTextAsync(string suggestedName, string text);
}
