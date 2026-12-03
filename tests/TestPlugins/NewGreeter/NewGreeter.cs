using GreeterBase;
using Helper;

namespace NewGreeter;

public sealed class NewGreeter : BaseGreeter
{
    public override string Greet() => $"NewGreeter + {Phrase.Text}";
}
