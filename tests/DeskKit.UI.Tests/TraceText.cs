using System.Diagnostics;

namespace DeskKit.UI.Tests;

/// <summary>收集寫到 <see cref="Trace"/> 的文字。</summary>
internal sealed class TraceText : TraceListener
{
    private readonly StringWriter _text = new();

    public TraceText() => Trace.Listeners.Add(this);

    public string Text => _text.ToString();

    public override void Write(string? message) => _text.Write(message);

    public override void WriteLine(string? message) => _text.WriteLine(message);

    protected override void Dispose(bool disposing)
    {
        Trace.Listeners.Remove(this);
        base.Dispose(disposing);
    }
}
