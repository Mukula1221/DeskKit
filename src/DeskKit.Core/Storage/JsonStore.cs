using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DeskKit.Core.Storage;

/// <summary>
/// 把一份設定存成 JSON 檔，啟動時讀回來。檔案壞掉時改名留著，用預設值重新開始。
/// </summary>
/// <remarks>
/// <para>
/// 讀檔時，檔案裡沒有的欄位用 <c>defaultValue</c> 的值，巢狀物件裡的欄位也一樣，所以舊版程式存的檔案在新版仍然讀得進來。
/// 檔案裡多出來的欄位會略過。列舉存成文字，檔案裡的數字（包含 <c>"7"</c> 這種數字文字）不接受。
/// </para>
/// <para>
/// 只有物件欄位會逐個欄位往下合併。字典不合併：檔案裡有字典就整份取代 <c>defaultValue</c> 的字典，
/// 檔案裡沒有這個字典才用 <c>defaultValue</c> 的。所以使用者刪掉的字典項目不會在下次啟動回來。
/// </para>
/// <para>
/// <b>清單和字典裡面的物件沒有預設值可以補。</b>之後替這種物件加欄位，要在建構子的參數寫預設值，或讓欄位可以是 null。
/// 都沒有的話，舊檔案讀得進來，但是那個欄位會是 null（數字是 0），之後每次 <see cref="Update"/> 都可能丟 <see cref="JsonException"/>：
/// </para>
/// <code>
/// record Settings(IReadOnlyList&lt;Channel&gt; Channels);
/// record Channel(string Id, string Sound = "ding"); // Sound 是後來才加的，舊檔案的項目會得到 "ding"
/// </code>
/// <para>
/// 這些情況算檔案壞掉：不是 JSON 物件、JSON 語法錯誤、值的型別不對、列舉值不認得、非 nullable 欄位是 null、
/// 重複的欄位，文字裡有只剩一半的 surrogate（例如 <c>"\uD800"</c>），
/// 或 <typeparamref name="T"/> 的建構子丟 <see cref="ArgumentException"/>（例如值不合法）。
/// 其他例外（例如 <typeparamref name="T"/> 本身無法被反序列化）代表程式有問題，不是檔案的問題，
/// 會直接丟給呼叫端，檔案原封不動。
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
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private readonly string _path;
    private readonly object _gate = new();
    private volatile T _current;

    /// <summary>讀取設定檔。檔案不存在就用 <paramref name="defaultValue"/>，而且不會建立檔案。</summary>
    /// <param name="path">設定檔路徑。</param>
    /// <param name="defaultValue">預設值，也是檔案缺欄位時的補值。序列化後要是 JSON 物件。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> 是空字串，或 <paramref name="defaultValue"/> 序列化後不是 JSON 物件。</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> 無法被反序列化，例如有多個帶參數的建構子。檔案不會被改名。</exception>
    /// <exception cref="IOException">讀不到檔案，或壞掉的檔案無法改名。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限讀取或改名。</exception>
    public JsonStore(string path, T defaultValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(defaultValue);
        _path = Path.GetFullPath(path);

        if (JsonSerializer.SerializeToNode(defaultValue, Options) is not JsonObject defaults)
            throw new ArgumentException("defaultValue 序列化後必須是 JSON 物件。", nameof(defaultValue));

        var bytes = AtomicFile.ReadAllBytes(_path);
        if (bytes is null)
        {
            _current = defaultValue;
            return;
        }

        // ReadAllText 會去掉 UTF-8 BOM，這裡要自己去
        var text = Encoding.UTF8.GetString(bytes).TrimStart((char)0xFEFF);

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

    /// <summary>
    /// 設定存進檔案之後觸發。在鎖外面、呼叫 <see cref="Update"/> 的那個執行緒上執行。
    /// handler 丟的例外會從 <see cref="Update"/> 丟出來，但是這時候設定已經存好了，其他 handler 也都會呼叫到。
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// 用 <paramref name="change"/> 算出新的設定，寫進檔案，成功後才換掉 <see cref="Current"/> 並觸發 <see cref="Changed"/>。
    /// 同一時間只有一個 <see cref="Update"/> 在執行，所以多個執行緒同時加一不會漏算。
    /// </summary>
    /// <param name="change">收到目前的值，回傳新的值。要回傳新物件（例如用 <c>with</c>），不要直接改傳進來的物件。
    /// 在鎖裡面執行，裡面不要再呼叫 <see cref="Update"/>。</param>
    /// <exception cref="ArgumentNullException"><paramref name="change"/> 是 null。</exception>
    /// <exception cref="InvalidOperationException"><paramref name="change"/> 回傳 null。</exception>
    /// <exception cref="JsonException">新的值不能存成 JSON，例如非 nullable 的欄位是 null。檔案和 <see cref="Current"/> 都不變。</exception>
    /// <exception cref="NotSupportedException">新的值裡有 JSON 不支援的型別，例如 <see cref="Type"/>。檔案和 <see cref="Current"/> 都不變。</exception>
    /// <exception cref="IOException">寫檔失敗。檔案和 <see cref="Current"/> 都不變。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限寫檔。檔案和 <see cref="Current"/> 都不變。</exception>
    /// <exception cref="AggregateException">
    /// 有兩個以上的 <see cref="Changed"/> handler 丟例外。<b>設定已經存好了。</b>只有一個丟例外的話，丟出來的就是那個例外，設定也已經存好了。
    /// </exception>
    public void Update(Func<T, T> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        lock (_gate)
        {
            var next = change(_current) ?? throw new InvalidOperationException("change 不能回傳 null。");
            AtomicFile.Write(_path, JsonSerializer.SerializeToUtf8Bytes(next, Options));
            _current = next;
        }

        RaiseChanged();
    }

    // 分開呼叫，一個 handler 壞掉時其他的還是收得到
    private void RaiseChanged()
    {
        var errors = new List<Exception>();
        foreach (var handler in Delegate.EnumerateInvocationList(Changed))
        {
            try
            {
                handler();
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        }

        if (errors.Count == 1) ExceptionDispatchInfo.Throw(errors[0]);
        if (errors.Count > 1) throw new AggregateException("設定已經存好，但是有幾個 Changed 的 handler 丟例外。", errors);
    }

    // 回傳 null 代表檔案壞了
    private static T? TryLoad(string text, JsonObject defaults)
    {
        try
        {
            if (!CanReadAllText(text) || JsonNode.Parse(text) is not JsonObject fromFile) return null;

            // System.Text.Json 對不可變 record 缺的欄位會給 default(T)，所以先把檔案疊在預設值上再讀
            Merge(defaults, fromFile, Options.GetTypeInfo(typeof(T)));
            return defaults.Deserialize<T>(Options);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return null;
        }
    }

    // 只剩一半的 surrogate 變不成 string，讀的時候丟 InvalidOperationException。T 寫錯時丟的也是這一種，
    // 一起接住的話，程式的錯會被當成檔案壞掉。所以合併之前，先把每個文字和欄位名稱讀過一次
    private static bool CanReadAllText(string json)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        while (reader.Read())
        {
            if (reader.TokenType is not (JsonTokenType.String or JsonTokenType.PropertyName)) continue;

            try
            {
                reader.GetString();
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        return true;
    }

    // 只往「物件」裡面合併。字典是整份取代，不然使用者刪掉的項目下次啟動又回來了
    private static void Merge(JsonObject target, JsonObject source, JsonTypeInfo type)
    {
        foreach (var (key, value) in source)
        {
            var property = type.Properties.FirstOrDefault(p => p.Name == key);
            var propertyType = property is null ? null : Options.GetTypeInfo(property.PropertyType);

            if (propertyType?.Kind == JsonTypeInfoKind.Object && value is JsonObject sourceChild && target[key] is JsonObject targetChild)
                Merge(targetChild, sourceChild, propertyType);
            else
                target[key] = value?.DeepClone();
        }
    }

    private static string BrokenPath(string path) =>
        Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)}.broken{Path.GetExtension(path)}");
}
