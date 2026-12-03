using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DeskKit.Core.Storage;

/// <summary>
/// 把一份設定存成 JSON 檔，啟動時讀回來。檔案壞掉時改名留著，用預設值重新開始。
/// </summary>
/// <remarks>
/// <para>
/// 讀檔時，檔案裡沒有的欄位用 <c>defaultValue</c> 的值，巢狀物件裡的欄位也一樣，所以舊版程式存的檔案在新版仍然讀得進來。
/// 檔案裡多出來的欄位會略過。列舉存成文字。
/// </para>
/// <para>
/// 字典也照欄位合併：<c>defaultValue</c> 的字典裡有的項目，檔案裡沒有的話會自己回來。
/// 所以使用者從字典刪掉的項目，只要 <c>defaultValue</c> 還有，下次啟動就會回來。
/// </para>
/// <para>可以從多個執行緒使用。</para>
/// </remarks>
/// <typeparam name="T">設定的型別。建議用不可變的 record，用 <c>with</c> 產生新的值。</typeparam>
public sealed class JsonStore<T> where T : class
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        // 非 nullable 的欄位遇到 null 要算壞掉，不能悄悄變成 null
        RespectNullableAnnotations = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly object _gate = new();
    private volatile T _current;

    /// <summary>讀取設定檔。檔案不存在就用 <paramref name="defaultValue"/>，而且不會建立檔案。</summary>
    /// <param name="path">設定檔路徑。</param>
    /// <param name="defaultValue">預設值，也是檔案缺欄位時的補值。序列化後要是 JSON 物件。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> 是空字串，或 <paramref name="defaultValue"/> 序列化後不是 JSON 物件。</exception>
    /// <exception cref="IOException">讀不到檔案，或壞掉的檔案無法改名。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限讀取或改名。</exception>
    public JsonStore(string path, T defaultValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(defaultValue);
        _path = Path.GetFullPath(path);

        if (JsonSerializer.SerializeToNode(defaultValue, Options) is not JsonObject defaults)
            throw new ArgumentException("defaultValue 序列化後必須是 JSON 物件。", nameof(defaultValue));

        string text;
        try
        {
            text = File.ReadAllText(_path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            _current = defaultValue;
            return;
        }

        var loaded = TryLoad(text, defaults);
        if (loaded is null)
        {
            WasBroken = true;
            // overwrite：以前留下的 .broken 不能讓程式啟動失敗
            File.Move(_path, BrokenPath(_path), overwrite: true);
            _current = defaultValue;
        }
        else
        {
            _current = loaded;
        }
    }

    /// <summary>目前的設定值。可以從任何執行緒讀。</summary>
    public T Current => _current;

    /// <summary>啟動時讀到的設定檔是不是壞的。壞的話舊檔已經改名成「檔名.broken副檔名」，<see cref="Current"/> 是預設值。</summary>
    public bool WasBroken { get; }

    /// <summary>設定存進檔案之後觸發。在鎖外面、呼叫 <see cref="Update"/> 的那個執行緒上執行。</summary>
    public event Action? Changed;

    /// <summary>
    /// 用 <paramref name="change"/> 算出新的設定，寫進檔案，成功後才換掉 <see cref="Current"/> 並觸發 <see cref="Changed"/>。
    /// 同一時間只有一個 <see cref="Update"/> 在執行，所以多個執行緒同時加一不會漏算。
    /// </summary>
    /// <param name="change">收到目前的值，回傳新的值。要回傳新物件（例如用 <c>with</c>），不要直接改傳進來的物件。
    /// 在鎖裡面執行，裡面不要再呼叫 <see cref="Update"/>。</param>
    /// <exception cref="ArgumentNullException"><paramref name="change"/> 是 null。</exception>
    /// <exception cref="InvalidOperationException"><paramref name="change"/> 回傳 null。</exception>
    /// <exception cref="IOException">寫檔失敗。<see cref="Current"/> 維持原值。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限寫檔。<see cref="Current"/> 維持原值。</exception>
    public void Update(Func<T, T> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        lock (_gate)
        {
            var next = change(_current) ?? throw new InvalidOperationException("change 不能回傳 null。");
            AtomicFile.Write(_path, JsonSerializer.SerializeToUtf8Bytes(next, Options));
            _current = next;
        }

        Changed?.Invoke();
    }

    // 回傳 null 代表檔案壞了
    private static T? TryLoad(string text, JsonObject defaults)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject fromFile) return null;

            // System.Text.Json 對不可變 record 缺的欄位會給 default(T)，所以先把檔案疊在預設值上再讀
            Merge(defaults, fromFile);
            return defaults.Deserialize<T>(Options);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    private static void Merge(JsonObject target, JsonObject source)
    {
        foreach (var (key, value) in source)
        {
            if (value is JsonObject sourceChild && target[key] is JsonObject targetChild)
                Merge(targetChild, sourceChild);
            else
                target[key] = value?.DeepClone();
        }
    }

    private static string BrokenPath(string path) =>
        Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}.broken{Path.GetExtension(path)}");
}
