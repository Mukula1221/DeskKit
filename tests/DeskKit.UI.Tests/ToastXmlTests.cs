using System.Runtime.InteropServices;
using System.Xml.Linq;
using Avalonia.Labs.Notifications;
using Avalonia.Threading;
using DeskKit.Core.Toasts;

namespace DeskKit.UI.Tests;

/// <summary>
/// 通知的內容是 XML，裡面可以有從網路讀取的圖片。標題和內文是別人寫的，不能變成標籤。
/// Avalonia.Labs.Notifications 12.2.0 會把特殊字元換掉，這裡確認升級之後還是這樣。
/// </summary>
public sealed class ToastXmlTests
{
    [Fact]
    public Task TextFromOutside_CannotBecomeAnImageOrALink() => HeadlessApp.Run(() =>
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "只有 Windows 的通知是 XML。");
        const string title = """<image src="\\host\share\x.png"/> & &lt;b&gt;""";
        const string body = """</text><image src='http://host.invalid/x.png'/><text>]]> "a" 'b'""";
        const string id = """'/><actions><action content='x' activationType='protocol' arguments='http://host.invalid'/>""";

        var toast = XDocument.Parse(XmlOf(new Toast(id, title, body))).Root!;

        Assert.Equal(["toast", "visual", "binding", "text", "text"], toast.DescendantsAndSelf().Select(e => e.Name.LocalName));
        Assert.Equal([title, body], toast.Descendants("text").Select(t => t.Value));
        Assert.Equal(["launch"], toast.Attributes().Select(a => a.Name.LocalName));
        Assert.DoesNotContain("http:", (string)toast.Attribute("launch")!);
    });

    [Fact]
    public Task Buttons_BecomeActions_AndTheirTextStaysText() => HeadlessApp.Run(() =>
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "只有 Windows 的通知是 XML。");
        const string text = """a"<b>&'/><x>""";

        var toast = XDocument.Parse(XmlOf(new Toast("1", "標題", "內文") { Buttons = [new("read", text), new("open", "打開")] })).Root!;

        var actions = toast.Descendants("action").ToList();
        Assert.Equal([text, "打開"], actions.Select(a => (string)a.Attribute("content")!));
        Assert.All(actions, a => Assert.Equal(["content", "arguments"], a.Attributes().Select(x => x.Name.LocalName)));
    });

    // 用套件真正的程式組出 XML，但是不會顯示：這個測試程式沒有登記過，Windows 在最後一步一定會拒絕
    private static string XmlOf(Toast toast)
    {
        var type = typeof(INativeNotification).Assembly.GetType("Avalonia.Labs.Notifications.Windows.NativeNotificationManager", throwOnError: true)!;
        var system = new Remembering((INativeNotificationManager)Activator.CreateInstance(type)!);
        var service = new ToastService(system);
        Exception? error = null;
        service.Failed += e => error = e;

        service.Show(toast);
        Dispatcher.UIThread.RunJobs();

        const int elementNotFound = unchecked((int)0x80070490);
        Assert.True(error is COMException { HResult: elementNotFound }, $"應該在顯示的時候被 Windows 拒絕，實際上是：{error}");
        var created = system.Created!.GetType().GetProperty("CurrentNotification")!.GetValue(system.Created)!;
        Assert.True(ComWrappers.TryGetComInstance(created, out var native));
        return WinRt.XmlOf(native);
    }

    private sealed class Remembering(INativeNotificationManager inner) : INativeNotificationManager
    {
        public event EventHandler<NativeNotificationCompletedEventArgs>? NotificationCompleted
        {
            add => inner.NotificationCompleted += value;
            remove => inner.NotificationCompleted -= value;
        }

        public INativeNotification? Created { get; private set; }

        public IReadOnlyDictionary<uint, INativeNotification> ActiveNotifications => inner.ActiveNotifications;

        public INativeNotification? CreateNotification(string? category) => Created = inner.CreateNotification(category);

        public void CloseAll() => inner.CloseAll();
    }

    // .NET 沒有附 WinRT 的型別，只需要讀一個字串，所以直接照介面的順序呼叫：IInspectable 有 6 個函式，第 7 個是要的
    private static class WinRt
    {
        private static readonly Guid ToastNotification = new("997E2675-059E-4E60-8B06-1760917C8B80");
        private static readonly Guid XmlNodeSerializer = new("5CC5B382-E6DD-4991-ABEF-06D8D2E7BD0C");

        private delegate int Getter(nint self, out nint result);

        public static string XmlOf(nint toast)
        {
            var content = Get(toast, ToastNotification);
            var text = Get(content, XmlNodeSerializer);
            var characters = WindowsGetStringRawBuffer(text, out var length);
            var xml = Marshal.PtrToStringUni(characters, (int)length);
            _ = WindowsDeleteString(text);
            Marshal.Release(content);
            Marshal.Release(toast);
            return xml;
        }

        private static nint Get(nint instance, Guid interfaceId)
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(instance, in interfaceId, out var typed));
            var function = Marshal.ReadIntPtr(Marshal.ReadIntPtr(typed), 6 * nint.Size);
            Marshal.ThrowExceptionForHR(Marshal.GetDelegateForFunctionPointer<Getter>(function)(typed, out var result));
            Marshal.Release(typed);
            return result;
        }

        [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern nint WindowsGetStringRawBuffer(nint text, out uint length);

        [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int WindowsDeleteString(nint text);
    }
}
