using Contract;

namespace Faulty;

/// <summary>連讀取 Message 都會丟例外的例外，模擬插件作者寫錯的情況。</summary>
public sealed class BrokenException : Exception
{
    private readonly string? _details = null;

    public override string Message => $"長度 {_details!.Length}";
}

public sealed class SilentException : Exception
{
    public override string Message => null!;
}

public sealed class ThrowsABrokenException : IThrowsABrokenException
{
    public ThrowsABrokenException() => throw new BrokenException();
}

public sealed class ThrowsWithoutAMessage : IThrowsWithoutAMessage
{
    public ThrowsWithoutAMessage() => throw new SilentException();
}

// 失敗的是 Settings，所以 TypeInitializationException 有兩層
public sealed class ThrowsInAStaticConstructor : IThrowsInAStaticConstructor
{
    static ThrowsInAStaticConstructor() => Name = Settings.Name;

    public static string Name { get; }
}

internal static class Settings
{
    static Settings() => throw new TimeoutException("設定檔讀不到");

    public static string Name { get; } = "";
}

public sealed class ThrowsABrokenExceptionInAStaticConstructor : IThrowsABrokenExceptionInAStaticConstructor
{
    static ThrowsABrokenExceptionInAStaticConstructor() => throw new BrokenException();
}
