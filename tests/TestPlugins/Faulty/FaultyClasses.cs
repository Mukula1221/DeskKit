using Contract;
using GreeterBase;

namespace Faulty;

public sealed class ThrowsWhenCreated : IGreeter
{
    public ThrowsWhenCreated() => throw new TimeoutException("今天不想打招呼");

    public string Greet() => "";
}

public sealed class FirstOfTwo : IHasTwoClasses;

public sealed class SecondOfTwo : IHasTwoClasses;

public sealed class NeedsAName(string name) : INeedsArguments
{
    public string Name => name;
}

public abstract class AbstractOne : IHasNoUsableClass;

public interface IDerivedInterface : IHasNoUsableClass;

public class OpenGeneric<TItem> : IHasNoUsableClass;

public struct Struct : IHasNoUsableClass;

internal sealed class InternalOne : IHasNoUsableClass;

public abstract class AbstractBase : IHasOneUsableClass;

public sealed class UsableOne : AbstractBase;

public sealed class NeedsTheOther(UsableOne other) : IHasOneUsableClass
{
    public UsableOne Other => other;
}

public sealed class HasTwoConstructors : IHasTwoConstructors
{
    public HasTwoConstructors()
    {
    }

    // 類別本身載入得了，少了 GreeterBase.dll 的話，找建構式的時候才會失敗
    public HasTwoConstructors(BaseGreeter greeter) => Greeter = greeter;

    public object? Greeter { get; }
}
