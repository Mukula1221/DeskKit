using Contract;
using Helper;

namespace Greeter;

public sealed class Greeter : IGreeter
{
    // Helper 在第一次呼叫 Greet 的時候才會載入，不是建立物件的時候
    public string Greet() => $"Greeter + {Phrase.Text}";
}
