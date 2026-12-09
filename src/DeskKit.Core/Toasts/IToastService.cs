using System.Collections.ObjectModel;

namespace DeskKit.Core.Toasts;

/// <summary>一則系統通知的內容。不可變，可以從多個執行緒使用。</summary>
/// <param name="Id">由程式決定的識別名稱，不會顯示出來。不能是空字串，長度和內容沒有限制。</param>
/// <param name="Title">標題。可以直接放外面來的文字，<see cref="IToastService"/> 的實作要負責整理。</param>
/// <param name="Body">內文。可以直接放外面來的文字，最多顯示 2 行，多的行接在第二行後面。<see cref="IToastService"/> 的實作要負責整理。</param>
public sealed record Toast(string Id, string Title, string Body)
{
    private readonly ReadOnlyCollection<ToastButton> _buttons = ReadOnlyCollection<ToastButton>.Empty;

    /// <summary>
    /// 通知上的按鈕，照順序由左到右。預設沒有按鈕。設定時會複製一份，之後改原本的清單不會影響這則通知。
    /// 使用者按了按鈕會觸發 <see cref="IToastService.ButtonClicked"/>。
    /// </summary>
    /// <exception cref="ArgumentNullException">設成 null。</exception>
    public IReadOnlyList<ToastButton> Buttons
    {
        get => _buttons;
        init => _buttons = Array.AsReadOnly<ToastButton>([.. value ?? throw new ArgumentNullException(nameof(value))]);
    }

    /// <summary>標題、內文和 Id 都一樣，按鈕也照順序一樣，才算相等。</summary>
    /// <param name="other">要比較的通知。</param>
    /// <returns>兩則一樣的話是 true。</returns>
    public bool Equals(Toast? other) =>
        other is not null && Id == other.Id && Title == other.Title && Body == other.Body && _buttons.SequenceEqual(other._buttons);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Id);
        hash.Add(Title);
        hash.Add(Body);
        foreach (var button in _buttons)
            hash.Add(button);
        return hash.ToHashCode();
    }
}

/// <summary>通知上的一個按鈕。</summary>
/// <param name="Id">由程式決定的識別名稱，不會顯示出來，按了之後交給 <see cref="IToastService.ButtonClicked"/>。不能是空字串。</param>
/// <param name="Text">按鈕上的字，不能只有空白。<see cref="IToastService"/> 的實作要負責整理。</param>
public sealed record ToastButton(string Id, string Text);

/// <summary>
/// 跳出系統通知。放在 DeskKit.Core，不碰畫面的程式碼才能要求跳通知，又不用依賴畫面函式庫。
/// 實作要能從多個執行緒呼叫。
/// </summary>
/// <remarks>
/// 實作要先用 <see cref="Text.DisplayText.Clean(string, int, int)"/> 整理標題和內文：標題一行，內文最多 2 行。通知跳不出來的時候，<see cref="Show"/> 不能因此丟例外。
/// 觸發 <see cref="Clicked"/> 和 <see cref="ButtonClicked"/> 之前要先收掉那則通知。
/// 不能顯示按鈕的實作照樣跳通知，只是沒有按鈕，也不觸發 <see cref="ButtonClicked"/>。
/// </remarks>
public interface IToastService
{
    /// <summary>使用者點了一則通知，參數是 <see cref="Toast.Id"/>。在哪個執行緒觸發由實作決定，要寫在實作的說明裡。</summary>
    event Action<string>? Clicked;

    /// <summary>
    /// 使用者按了通知上的按鈕，參數是 <see cref="Toast.Id"/> 和 <see cref="ToastButton.Id"/>。按按鈕不算點了通知，不會觸發 <see cref="Clicked"/>。
    /// 在哪個執行緒觸發由實作決定，要寫在實作的說明裡。
    /// </summary>
    event Action<string, string>? ButtonClicked;

    /// <summary>跳出一則通知。同一個 <see cref="Toast.Id"/> 再呼叫一次，就是換掉原本那則的內容和按鈕。</summary>
    /// <param name="toast">通知的內容。</param>
    /// <exception cref="ArgumentNullException"><paramref name="toast"/>，或裡面的任何一項是 null，包含按鈕。</exception>
    /// <exception cref="ArgumentException"><see cref="Toast.Id"/> 是空字串，或按鈕不符合實作的限制。</exception>
    void Show(Toast toast);

    /// <summary>
    /// 收回一則通知，畫面上和通知中心裡的都拿掉。沒有這則通知時不做任何事。
    /// 使用者在別的地方看過內容之後要呼叫，例如直接打開程式看了那則訊息，不然通知會留在通知中心。點過的通知不用。
    /// </summary>
    /// <param name="id">要收回的 <see cref="Toast.Id"/>。</param>
    /// <exception cref="ArgumentNullException"><paramref name="id"/> 是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="id"/> 是空字串。</exception>
    void Withdraw(string id);
}
