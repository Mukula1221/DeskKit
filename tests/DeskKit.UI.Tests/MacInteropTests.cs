using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Labs.Notifications;
using DeskKit.UI.Mac;

namespace DeskKit.UI.Tests;

/// <summary>真的呼叫 macOS。測試沒有包成 .app，所以跳通知和 Dock 只能在真的程式上試。</summary>
public sealed class MacInteropTests
{
    private delegate void Block(nint block, nint value);

    private delegate nint Method(nint self, nint selector, nint text);

    // macOS 的函式庫在固定的位置，寫完整路徑才不會去別的地方找
    [Fact]
    public void NativeCalls_UseFullPaths()
    {
        var calls = typeof(MacApp).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(method => method.Attributes.HasFlag(MethodAttributes.PinvokeImpl))
            .ToList();

        Assert.NotEmpty(calls);
        Assert.All(calls, call =>
        {
            var library = call.GetCustomAttribute<DllImportAttribute>()!.Value;
            Assert.True(library.StartsWith("/usr/lib/", StringComparison.Ordinal) || library.StartsWith("/System/Library/Frameworks/", StringComparison.Ordinal), $"{call.Name} 從 {library} 載入");
        });
    }

    [Theory]
    [SupportedOSPlatform("macos")]
    [InlineData("")]
    [InlineData("中文 abc 😀\0後面")]
    [InlineData("壞掉的\uD83D")]
    public void Text_ComesBackUnchanged(string text)
    {
        SkipUnlessMac();
        var copy = ObjC.Text(text);

        Assert.Equal(text, ObjC.TextOf(copy));
        ObjC.Release(copy);
        Assert.Null(ObjC.TextOf(0));
    }

    [Fact]
    [SupportedOSPlatform("macos")]
    public void Array_KeepsItsItems()
    {
        SkipUnlessMac();
        using var temporary = ObjC.TemporaryObjects();
        var item = ObjC.Text("一");
        var array = ObjC.Array([item, item]);
        ObjC.Release(item);

        Assert.Equal(2, ObjC.Send(array, "count"));
        Assert.Equal("一", ObjC.TextOf(ObjC.Send(array, "objectAtIndex:", 1)));
        ObjC.Release(array);
    }

    [Fact]
    [SupportedOSPlatform("macos")]
    public void BlocksAndObjects_CallBack()
    {
        SkipUnlessMac();
        var called = new List<string>();

        var block = ObjC.Block(new Block((self, value) => called.Add($"block {value}")));
        ObjC.Invoker<Block>(block)(block, 42);

        // 系統會先複製一份再呼叫
        var copy = ObjC.Send(block, "copy");
        ObjC.Invoker<Block>(copy)(copy, 43);

        var item = ObjC.Create($"DeskKitTest{Guid.NewGuid():N}", "NSObject", ("sayHello:", "@@:@", new Method((_, _, text) =>
        {
            called.Add($"method {ObjC.TextOf(text)}");
            return text;
        })));
        var hello = ObjC.Text("你好");
        Assert.Equal(hello, ObjC.Send(item, "sayHello:", hello));
        ObjC.Release(hello);

        Assert.Equal(["block 42", "block 43", "method 你好"], called);
    }

    [Fact]
    [SupportedOSPlatform("macos")]
    public void MissingClass_IsExplained()
    {
        SkipUnlessMac();

        Assert.Contains("NoSuchClassInMacOS", Assert.Throws<PlatformNotSupportedException>(() => ObjC.Class("NoSuchClassInMacOS")).Message);
    }

    [Fact]
    [SupportedOSPlatform("macos")]
    public void ProcessSettings_DoNotFail()
    {
        SkipUnlessMac();

        MacApp.KeepTimersOnTime("DeskKit 的測試");
        _ = MacApp.ReducesMotion;
        Assert.Throws<ArgumentException>("reason", () => MacApp.KeepTimersOnTime(""));
    }

    // 沒有包成 .app 時呼叫通知中心，macOS 會讓程式當掉
    [Fact]
    [SupportedOSPlatform("macos")]
    public void WithoutABundle_ThereAreNoToasts()
    {
        SkipUnlessMac();
        Assert.SkipUnless(ObjC.BundleId is null, "測試包在 .app 裡執行");

        Assert.Throws<InvalidOperationException>(() => new MacNotificationCenter());
        var builder = AppBuilder.Configure<Application>();
        Assert.Same(builder, builder.WithToasts(new AppNotificationOptions()));
    }

    [Fact]
    public void WrongArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>("builder", () => ToastAppBuilderExtensions.WithToasts(null!, new AppNotificationOptions()));
        Assert.Throws<ArgumentNullException>("options", () => AppBuilder.Configure<Application>().WithToasts(null!));
    }

    private static void SkipUnlessMac() => Assert.SkipUnless(OperatingSystem.IsMacOS(), "只有 macOS 有這些功能");
}
