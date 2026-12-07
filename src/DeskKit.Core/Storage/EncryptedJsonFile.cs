using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DeskKit.Core.Storage;

/// <summary>
/// 把一份資料存成加密的 JSON 檔，檔案裡記著格式的版本。程式改了資料的格式之後，舊版本的檔案交給呼叫的程式轉換。
/// </summary>
/// <remarks>
/// <para>
/// 檔案內容是一個 JSON 物件，第一個屬性是 <c>"Version"</c>，後面接 <typeparamref name="T"/> 的屬性，
/// 例如 <c>{"Version":2,"Notes":[...]}</c>。所以 <typeparamref name="T"/> 自己不能有叫 <c>Version</c> 的屬性。
/// 加密交給 <see cref="EncryptedFile"/>。<see cref="EncryptedFile"/> 自己有加密格式的版本，和這裡的資料版本是兩件事。
/// </para>
/// <para>
/// 讀的時候：檔案壞掉（解不開、不是有版本的 JSON 物件、內容對不上 <typeparamref name="T"/>）就改名成「檔名.broken副檔名」留著，
/// 回傳 null。檔案比程式新就丟 <see cref="NewerFileVersionException"/>，檔案不動，不然新版程式的資料會被蓋掉。
/// 檔案比程式舊就交給 <c>upgrade</c> 轉換，轉換的結果不會馬上寫回去，要等呼叫 <see cref="Write"/>。
/// </para>
/// <para>可以從多個執行緒使用。</para>
/// </remarks>
/// <typeparam name="T">要存的資料。序列化後要是 JSON 物件，而且沒有叫 <c>Version</c> 的屬性。</typeparam>
public sealed class EncryptedJsonFile<T> where T : class
{
    private const string VersionProperty = "Version";

    private readonly EncryptedFile _file;
    private readonly string _path;
    private readonly int _version;
    private readonly JsonSerializerOptions _options;
    private readonly JsonSerializerOptions _writeOptions;
    private readonly object _gate = new();
    private volatile bool _wasBroken;

    /// <summary>建立存取物件，不會讀寫檔案。</summary>
    /// <param name="path">檔案路徑。</param>
    /// <param name="purpose">用途，規則和 <see cref="EncryptedFile"/> 的一樣。</param>
    /// <param name="key">金鑰，剛好 32 bytes。</param>
    /// <param name="version">這一版程式寫出來的格式版本，要大於 0。格式改了就加一。</param>
    /// <param name="options">序列化的選項。不給就用預設的。</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/>、<paramref name="purpose"/> 或 <paramref name="key"/> 是 null。</exception>
    /// <exception cref="ArgumentException">路徑或用途是空字串，用途有落單的 surrogate，或金鑰不是 32 bytes。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="version"/> 不大於 0。</exception>
    public EncryptedJsonFile(string path, string purpose, byte[] key, int version, JsonSerializerOptions? options = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        _file = new EncryptedFile(path, purpose, key);
        _path = path;
        _version = version;
        _options = options ?? new JsonSerializerOptions();

        // 縮排會讓檔案變大，寫出去的一律不縮排
        _writeOptions = _options.WriteIndented ? new JsonSerializerOptions(_options) { WriteIndented = false } : _options;
    }

    /// <summary>最近一次 <see cref="Read"/> 有沒有發現檔案壞了。壞的檔案已經改名留著。</summary>
    public bool WasBroken => _wasBroken;

    /// <summary>讀出檔案。</summary>
    /// <param name="upgrade">
    /// 檔案的版本比這一版舊時，用來轉換的函式。收到檔案的版本和整份 JSON 的根，回傳轉換後的資料。
    /// 讀不懂的話丟 <see cref="JsonException"/>，檔案會當作壞掉。丟其他例外會原樣往上丟，檔案不動。
    /// 只在這次呼叫期間使用根，不要留著。
    /// </param>
    /// <returns>檔案的內容。檔案不存在或壞掉時是 null。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="upgrade"/> 是 null。</exception>
    /// <exception cref="NewerFileVersionException">檔案是比較新的版本。檔案沒有被改動。</exception>
    /// <exception cref="IOException">讀檔失敗，或壞掉的檔案無法改名。檔案沒有被改動。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限讀取或改名。</exception>
    public T? Read(Func<int, JsonElement, T> upgrade)
    {
        ArgumentNullException.ThrowIfNull(upgrade);

        lock (_gate)
        {
            _wasBroken = false;

            byte[]? plain;
            try
            {
                plain = _file.Read();
            }
            catch (CryptographicException)
            {
                return MarkBroken();
            }

            if (plain is null) return null;

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(plain);
            }
            catch (JsonException)
            {
                return MarkBroken();
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty(VersionProperty, out var versionElement)
                    || versionElement.ValueKind != JsonValueKind.Number
                    || !versionElement.TryGetInt32(out var fileVersion)
                    || fileVersion < 1)
                {
                    return MarkBroken();
                }

                if (fileVersion > _version)
                    throw new NewerFileVersionException(fileVersion, _version);

                try
                {
                    return fileVersion < _version
                        ? upgrade(fileVersion, root)
                        : JsonSerializer.Deserialize<T>(WithoutVersion(root), _options) ?? throw new JsonException("檔案的內容是 null。");
                }
                catch (JsonException)
                {
                    return MarkBroken();
                }
            }
        }
    }

    /// <summary>加密後整份寫進檔案，取代原本的內容，檔案裡記的版本是建立時給的版本。</summary>
    /// <param name="value">要保存的資料。</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> 是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> 序列化後不是 JSON 物件，或已經有 <c>Version</c> 屬性。什麼都不會寫。</exception>
    /// <exception cref="IOException">寫檔失敗，舊檔案不變。</exception>
    /// <exception cref="UnauthorizedAccessException">沒有權限寫入。</exception>
    public void Write(T value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var body = JsonSerializer.SerializeToUtf8Bytes(value, _writeOptions);
        if (!IsObject(body, out var isEmpty, out var hasVersion))
            throw new ArgumentException("資料序列化後必須是 JSON 物件。", nameof(value));
        if (hasVersion)
            throw new ArgumentException($"資料不能自己有 {VersionProperty} 屬性，版本由這個類別記。", nameof(value));

        // 序列化的結果直接接在版本後面，不經過 JSON 樹，資料大的時候才不會多花好幾倍的時間
        var prefix = Encoding.UTF8.GetBytes($$"""{"{{VersionProperty}}":{{_version}}""");
        byte[] result;
        if (isEmpty)
        {
            result = new byte[prefix.Length + 1];
            prefix.CopyTo(result, 0);
            result[^1] = (byte)'}';
        }
        else
        {
            // body 是 { 開頭，換成版本和逗號
            result = new byte[prefix.Length + body.Length];
            prefix.CopyTo(result, 0);
            body.CopyTo(result, prefix.Length);
            result[prefix.Length] = (byte)',';
        }

        lock (_gate) _file.Write(result);
    }

    // 只看最外層的屬性名稱，裡面的值整個跳過，所以裡面叫 Version 的屬性不算
    private static bool IsObject(byte[] json, out bool isEmpty, out bool hasVersion)
    {
        isEmpty = false;
        hasVersion = false;
        var reader = new Utf8JsonReader(json);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (reader.ValueTextEquals(VersionProperty)) hasVersion = true;
            reader.Read();
            reader.Skip();
        }

        isEmpty = json.Length == 2;
        return true;
    }

    private byte[] WithoutVersion(JsonElement root)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
        {
            writer.WriteStartObject();
            foreach (var property in root.EnumerateObject())
            {
                if (property.NameEquals(VersionProperty)) continue;
                property.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    private T? MarkBroken()
    {
        // overwrite：以前留下的 .broken 不能讓程式讀不了檔
        File.Move(_path, BrokenFile.PathFor(_path), overwrite: true);
        _wasBroken = true;
        return null;
    }

    // 預設的 writer 不看 options 的 Encoder，中文會全部變成 \uXXXX，檔案大一倍
    private JsonWriterOptions WriterOptions => new() { Encoder = _options.Encoder };
}
