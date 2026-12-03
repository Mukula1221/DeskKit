using Contract;

namespace GreeterBase;

/// <summary>只有插件自己帶、主程式沒有的函式庫。</summary>
public abstract class BaseGreeter : IGreeter
{
    public abstract string Greet();
}
