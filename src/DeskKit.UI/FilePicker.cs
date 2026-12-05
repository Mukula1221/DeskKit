using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace DeskKit.UI;

/// <summary>用作業系統選擇檔案的視窗，讀寫一種檔案，例如匯入和匯出設定。</summary>
/// <remarks>只能在畫面執行緒（UI thread）上使用。</remarks>
public sealed class FilePicker : IFilePicker
{
    private const int DefaultMaxBytes = 1024 * 1024;

    // 遇到壞掉的內容要丟例外，不能悄悄換成別的字
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly IStorageProvider _storage;
    private readonly FilePickerFileType _type;
    private readonly string _extension;
    private readonly int _maxBytes;

    /// <summary>建立只處理一種檔案的選擇器。這時候還不會打開視窗。</summary>
    /// <param name="owner">選擇檔案的視窗要跟著哪一個視窗。</param>
    /// <param name="typeName">這種檔案的名稱，顯示在選擇檔案的視窗，例如 <c>設定檔</c>。</param>
    /// <param name="extension">副檔名，只能有英文字母和數字，不含點，例如 <c>json</c>。</param>
    /// <param name="maxBytes">讀檔時最多接受幾個 byte，預設是 1 MB。</param>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/>、<paramref name="typeName"/> 或 <paramref name="extension"/> 是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="typeName"/> 是空字串，或 <paramref name="extension"/> 不合規定。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> 小於 1，或大於 <see cref="Array.MaxLength"/> 減 1。</exception>
    public FilePicker(TopLevel owner, string typeName, string extension, int maxBytes = DefaultMaxBytes)
        : this(StorageOf(owner), typeName, extension, maxBytes)
    {
    }

    // 給測試傳假的選擇檔案視窗進來
    internal FilePicker(IStorageProvider storage, string typeName, string extension, int maxBytes)
    {
        ArgumentException.ThrowIfNullOrEmpty(typeName);
        ArgumentException.ThrowIfNullOrEmpty(extension);
        if (!extension.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException($"副檔名只能有英文字母和數字，不含點，例如 json，不能是「{extension}」。", nameof(extension));
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(maxBytes, Array.MaxLength);

        _storage = storage;
        _type = new FilePickerFileType(typeName) { Patterns = [$"*.{extension}"] };
        _extension = extension;
        _maxBytes = maxBytes;
    }

    /// <inheritdoc />
    public async Task<string?> ReadTextAsync()
    {
        var bytes = await ReadBytesAsync();
        if (bytes is null)
            return null;

        try
        {
            return Utf8.GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException e)
        {
            throw new InvalidDataException("這不是 UTF-8 的文字檔。", e);
        }
    }

    /// <inheritdoc />
    public async Task<byte[]?> ReadBytesAsync()
    {
        var files = await _storage.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [_type] });
        if (files.Count == 0)
            return null;

        using var file = files[0];
        await using var stream = await file.OpenReadAsync();
        return await ReadAsync(stream);
    }

    /// <inheritdoc />
    public Task<bool> WriteTextAsync(string suggestedName, string text)
    {
        ArgumentNullException.ThrowIfNull(suggestedName);
        ArgumentNullException.ThrowIfNull(text);
        return WriteAsync(suggestedName, text);
    }

    private static IStorageProvider StorageOf(TopLevel owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return owner.StorageProvider;
    }

    // 檔案回報的大小不一定是真的，所以看實際讀到多少。多讀一個 byte 就知道有沒有超過
    private async Task<byte[]> ReadAsync(Stream stream)
    {
        using var bytes = new MemoryStream();
        var buffer = new byte[Math.Min(_maxBytes + 1, 64 * 1024)];
        while (await stream.ReadAsync(buffer) is var count and > 0)
        {
            bytes.Write(buffer, 0, count);
            if (bytes.Length > _maxBytes)
                throw new InvalidDataException($"檔案太大，最多只能 {Describe(_maxBytes)}。");
        }

        return bytes.ToArray();
    }

    private static string Describe(int bytes) => bytes switch
    {
        < 1024 => $"{bytes} byte",
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.#} MB"),
    };

    private async Task<bool> WriteAsync(string suggestedName, string text)
    {
        // 先轉好再打開檔案，轉不了的時候才不會把舊的內容清掉
        var bytes = Utf8.GetBytes(text);

        using var file = await _storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedName,
            DefaultExtension = _extension,
            FileTypeChoices = [_type],
            ShowOverwritePrompt = true,
        });
        if (file is null)
            return false;

        await using var stream = await file.OpenWriteAsync();

        // 不是每個平台打開檔案時都會清空，舊的內容比較長的話，後面會留下一段
        if (stream.CanSeek)
            stream.SetLength(0);
        await stream.WriteAsync(bytes);
        return true;
    }
}
