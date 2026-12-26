using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DeskKit.UI.Mac;

/// <summary>呼叫 macOS 的 Objective-C 物件。物件都用指標表示，0 是 nil。</summary>
[SupportedOSPlatform("macos")]
internal static class ObjC
{
    private const string Runtime = "/usr/lib/libobjc.A.dylib";
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private const int BlockIsGlobal = 1 << 28;

    // macOS 只拿到函式的位置，GC 不知道還有人在用
    private static readonly List<Delegate> Callbacks = [];

    /// <summary>程式的 bundle identifier。沒有包成 .app 的話是 null，這時候很多系統功能不能用，有的一呼叫程式就會當掉。</summary>
    public static string? BundleId => TextOf(CFBundleGetIdentifier(CFBundleGetMainBundle()));

    /// <exception cref="PlatformNotSupportedException">這一版的 macOS 沒有這個類別，或它的 framework 還沒有載入。</exception>
    public static nint Class(string name) => objc_getClass(name) is var found && found != 0 ? found : throw new PlatformNotSupportedException($"macOS 沒有 {name}。");

    public static nint Send(nint target, string selector) => objc_msgSend(target, sel_registerName(selector));

    public static nint Send(nint target, string selector, nint first) => objc_msgSend(target, sel_registerName(selector), first);

    public static nint Send(nint target, string selector, nint first, nint second) => objc_msgSend(target, sel_registerName(selector), first, second);

    public static nint Send(nint target, string selector, nint first, nint second, nint third) =>
        objc_msgSend(target, sel_registerName(selector), first, second, third);

    public static nint Send(nint target, string selector, nint first, nint second, nint third, nint fourth) =>
        objc_msgSend(target, sel_registerName(selector), first, second, third, fourth);

    /// <summary>BOOL 只有最低的 byte 有意義，上面的可能有別的東西。</summary>
    public static bool IsTrue(nint value) => (byte)value != 0;

    /// <summary>建立 NSString，用完要 <see cref="Release"/>。什麼字都可以，包含落單的 surrogate。</summary>
    public static nint Text(string text) => CFStringCreateWithCharacters(0, text, text.Length);

    public static string? TextOf(nint text)
    {
        if (text == 0) return null;
        var characters = new char[CFStringGetLength(text)];
        CFStringGetCharacters(text, new CFRange(0, characters.Length), characters);
        return new string(characters);
    }

    public static void Release(nint target)
    {
        if (target != 0) CFRelease(target);
    }

    /// <summary>建立 NSArray，用完要 <see cref="Release"/>。會自己留住裡面的物件。</summary>
    public static nint Array(IEnumerable<nint> items)
    {
        var array = Send(Send(Class("NSMutableArray"), "alloc"), "init");
        foreach (var item in items) Send(array, "addObject:", item);
        return array;
    }

    /// <summary>系統回傳的暫時物件在結束時一起放掉。背景執行緒沒有這個的話，每呼叫一次就漏一點記憶體。</summary>
    public static Pool TemporaryObjects() => new(objc_autoreleasePoolPush());

    /// <summary>
    /// 把函式包成 block，當成完成時要呼叫的東西。第一個參數是 block 自己。不會釋放，所以整支程式只建立一次。
    /// </summary>
    public static nint Block(Delegate callback)
    {
        const int literal = 32;
        var block = Marshal.AllocHGlobal(literal + 16);
        Marshal.WriteIntPtr(block, 0, NativeLibrary.GetExport(NativeLibrary.Load(LibSystem), "_NSConcreteGlobalBlock"));
        Marshal.WriteInt32(block, 8, BlockIsGlobal);
        Marshal.WriteInt32(block, 12, 0);
        Marshal.WriteIntPtr(block, 16, FunctionPointer(callback));
        Marshal.WriteIntPtr(block, 24, block + literal);

        // descriptor：保留的 8 個 byte，和 block 的大小
        Marshal.WriteInt64(block, literal, 0);
        Marshal.WriteInt64(block, literal + 8, literal);
        return block;
    }

    /// <summary>呼叫系統給的 block 要用的函式，用法是 <c>Invoker&lt;T&gt;(block)(block, 其他參數)</c>。</summary>
    public static T Invoker<T>(nint block)
        where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(block, 16));

    /// <summary>建立一個實作 <paramref name="protocol"/> 的物件，一直留著。整支程式只能建立一次，名稱不能和別的類別一樣。</summary>
    public static nint Create(string className, string protocol, params (string Selector, string Types, Delegate Method)[] methods)
    {
        var type = objc_allocateClassPair(Class("NSObject"), className, 0);
        if (type == 0) throw new InvalidOperationException($"建立不了 {className}，可能已經有了。");

        class_addProtocol(type, objc_getProtocol(protocol));
        foreach (var (selector, types, method) in methods)
        {
            if (class_addMethod(type, sel_registerName(selector), FunctionPointer(method), types) == 0)
                throw new InvalidOperationException($"{className} 加不進 {selector}。");
        }

        objc_registerClassPair(type);
        return Send(Send(type, "alloc"), "init");
    }

    private static nint FunctionPointer(Delegate callback)
    {
        lock (Callbacks) Callbacks.Add(callback);
        return Marshal.GetFunctionPointerForDelegate(callback);
    }

    [DllImport(Runtime, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern nint objc_getClass(string name);

    [DllImport(Runtime, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern nint objc_getProtocol(string name);

    [DllImport(Runtime, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern nint sel_registerName(string name);

    [DllImport(Runtime, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern nint objc_allocateClassPair(nint parent, string name, nint extraBytes);

    [DllImport(Runtime)]
    private static extern void objc_registerClassPair(nint type);

    [DllImport(Runtime)]
    private static extern byte class_addProtocol(nint type, nint protocol);

    [DllImport(Runtime, CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern byte class_addMethod(nint type, nint selector, nint method, string types);

    [DllImport(Runtime)]
    private static extern nint objc_autoreleasePoolPush();

    [DllImport(Runtime)]
    private static extern void objc_autoreleasePoolPop(nint pool);

    [DllImport(Runtime)]
    private static extern nint objc_msgSend(nint target, nint selector);

    [DllImport(Runtime)]
    private static extern nint objc_msgSend(nint target, nint selector, nint first);

    [DllImport(Runtime)]
    private static extern nint objc_msgSend(nint target, nint selector, nint first, nint second);

    [DllImport(Runtime)]
    private static extern nint objc_msgSend(nint target, nint selector, nint first, nint second, nint third);

    [DllImport(Runtime)]
    private static extern nint objc_msgSend(nint target, nint selector, nint first, nint second, nint third, nint fourth);

    [DllImport(CoreFoundation)]
    private static extern nint CFBundleGetMainBundle();

    [DllImport(CoreFoundation)]
    private static extern nint CFBundleGetIdentifier(nint bundle);

    [DllImport(CoreFoundation, CharSet = CharSet.Unicode)]
    private static extern nint CFStringCreateWithCharacters(nint allocator, string characters, nint length);

    [DllImport(CoreFoundation)]
    private static extern nint CFStringGetLength(nint text);

    [DllImport(CoreFoundation, CharSet = CharSet.Unicode)]
    private static extern void CFStringGetCharacters(nint text, CFRange range, [Out] char[] characters);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(nint target);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CFRange(nint location, nint length)
    {
        public readonly nint Location = location;
        public readonly nint Length = length;
    }

    public readonly struct Pool(nint pool) : IDisposable
    {
        public void Dispose() => objc_autoreleasePoolPop(pool);
    }
}
