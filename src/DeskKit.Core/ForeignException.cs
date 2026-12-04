namespace DeskKit.Core;

/// <summary>讀別人寫的例外。例外可能是插件自己的型別，讀 Message 或呼叫 ToString 就是在執行別人的程式碼，可能又丟一個例外。</summary>
internal static class ForeignException
{
    /// <summary>讀出例外的文字。讀的時候又丟例外，或讀到的是 null 或空白，都回傳 null。</summary>
    public static string? TryRead(Exception error, Func<Exception, string?> read)
    {
        try
        {
            return read(error) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
