using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;

namespace DeskKit.Platform.Tests;

/// <summary>測試故意丟的例外，型別不同才不會攔到別的。</summary>
internal sealed class MarkedException(string message) : Exception(message);

/// <summary>
/// 等沒有人接的例外。每個程序只能設定一次處理方式，所以放在 static。
/// 只攔下測試自己丟的例外，其他的照樣讓程序結束。
/// </summary>
internal static class UnhandledExceptions
{
    private static readonly ConcurrentDictionary<Exception, TaskCompletionSource> Expected = new();

    static UnhandledExceptions() => ExceptionHandling.SetUnhandledExceptionHandler(
        ex => Expected.TryGetValue(ex, out var seen) && seen.TrySetResult());

    public static Task Expect(MarkedException error)
    {
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Expected[error] = seen;
        return seen.Task;
    }
}
