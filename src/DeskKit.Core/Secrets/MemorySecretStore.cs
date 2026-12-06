namespace DeskKit.Core.Secrets;

/// <summary>
/// 把密碼只放在記憶體裡，程式關掉就沒了。給測試和示範用，不要拿來保管真正的密碼。
/// 名稱區分大小寫。可以從多個執行緒呼叫。<see cref="object.ToString"/> 不含任何密碼。
/// </summary>
public sealed class MemorySecretStore : ISecretStore
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <inheritdoc />
    public string? Read(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        lock (_gate) return _values.GetValueOrDefault(name);
    }

    /// <inheritdoc />
    public void Write(string name, string value)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(value);
        lock (_gate) _values[name] = value;
    }

    /// <inheritdoc />
    public void Delete(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        lock (_gate) _values.Remove(name);
    }

    /// <inheritdoc />
    public void DeleteStartingWith(string prefix)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        if (prefix.AsSpan().IndexOfAny('*', '\0') >= 0)
            throw new ArgumentException("prefix 不能有 * 或 NUL 字元。", nameof(prefix));
        lock (_gate)
        {
            foreach (var name in _values.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
                _values.Remove(name);
        }
    }
}
