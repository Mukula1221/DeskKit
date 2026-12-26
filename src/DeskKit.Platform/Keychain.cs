using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DeskKit.Platform;

/// <summary>macOS 的鑰匙圈，一筆密碼用 service 和 account 找。回傳值是 macOS 的 <c>OSStatus</c>，0 是成功。測試換成假的。</summary>
internal interface IKeychain
{
    /// <param name="service">程式的名稱。</param>
    /// <param name="account">密碼的名稱。</param>
    /// <param name="secret">密碼的內容，固定在同一個位置，用完要清掉。沒有成功是空的。</param>
    int Read(string service, string account, out byte[] secret);

    /// <param name="service">程式的名稱。</param>
    /// <param name="account">密碼的名稱。</param>
    /// <param name="secret">要固定在同一個位置，函式結束前 macOS 會直接讀。</param>
    int Write(string service, string account, byte[] secret);

    int Delete(string service, string account);

    /// <summary>列出這個程式存過哪些，不會讀出密碼，所以 macOS 不會問使用者。</summary>
    int List(string service, out IReadOnlyList<string> accounts);

    /// <summary>macOS 對錯誤碼的說明。</summary>
    string Describe(int status);
}

/// <summary>用 Security.framework 的 <c>SecItem</c> 存取使用者的登入鑰匙圈。</summary>
[SupportedOSPlatform("macos")]
internal sealed class Keychain : IKeychain
{
    public const int NotFound = -25300;
    private const int Duplicate = -25299;

    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private static readonly nint SecurityLibrary = NativeLibrary.Load(Security);
    private static readonly nint CoreFoundationLibrary = NativeLibrary.Load(CoreFoundation);

    // 這些常數是匯出的變數，內容才是 CFString 或 CFBoolean 的位置
    private static readonly nint Class = Constant(SecurityLibrary, "kSecClass");
    private static readonly nint GenericPassword = Constant(SecurityLibrary, "kSecClassGenericPassword");
    private static readonly nint Service = Constant(SecurityLibrary, "kSecAttrService");
    private static readonly nint Account = Constant(SecurityLibrary, "kSecAttrAccount");
    private static readonly nint Label = Constant(SecurityLibrary, "kSecAttrLabel");
    private static readonly nint ValueData = Constant(SecurityLibrary, "kSecValueData");
    private static readonly nint ReturnData = Constant(SecurityLibrary, "kSecReturnData");
    private static readonly nint ReturnAttributes = Constant(SecurityLibrary, "kSecReturnAttributes");
    private static readonly nint MatchLimit = Constant(SecurityLibrary, "kSecMatchLimit");
    private static readonly nint MatchLimitAll = Constant(SecurityLibrary, "kSecMatchLimitAll");
    private static readonly nint True = Constant(CoreFoundationLibrary, "kCFBooleanTrue");
    private static readonly nint NoAllocator = Constant(CoreFoundationLibrary, "kCFAllocatorNull");

    public int Read(string service, string account, out byte[] secret)
    {
        secret = [];
        using var query = Query(service, account);
        query.Set(ReturnData, True);
        var status = SecItemCopyMatching(query.Pointer, out var found);
        if (status != 0) return status;

        try
        {
            var size = (int)CFDataGetLength(found);
            if (size == 0) return 0;

            var bytes = CFDataGetBytePtr(found);
            secret = GC.AllocateUninitializedArray<byte>(size, pinned: true);
            Marshal.Copy(bytes, secret, 0, size);

            // 這一份是 macOS 複製給我們的，放開之前先清掉
            Marshal.Copy(new byte[size], 0, bytes, size);
            return 0;
        }
        finally
        {
            CFRelease(found);
        }
    }

    public int Write(string service, string account, byte[] secret)
    {
        // 直接指到 secret，不讓 CoreFoundation 另外複製一份清不掉的
        var data = CFDataCreateWithBytesNoCopy(0, secret, secret.Length, NoAllocator);
        try
        {
            using var query = Query(service, account);
            using var change = new Dictionary();
            change.Set(ValueData, data);
            var status = SecItemUpdate(query.Pointer, change.Pointer);
            if (status != NotFound) return status;

            query.Set(ValueData, data);
            query.SetText(Label, service);
            status = SecItemAdd(query.Pointer, 0);

            // 同時有別人存了同一筆
            return status == Duplicate ? UpdateAgain(service, account, change) : status;
        }
        finally
        {
            CFRelease(data);
        }
    }

    public int Delete(string service, string account)
    {
        using var query = Query(service, account);
        return SecItemDelete(query.Pointer);
    }

    public int List(string service, out IReadOnlyList<string> accounts)
    {
        accounts = [];
        using var query = Query(service, account: null);
        query.Set(ReturnAttributes, True);
        query.Set(MatchLimit, MatchLimitAll);
        var status = SecItemCopyMatching(query.Pointer, out var found);
        if (status != 0) return status;

        try
        {
            var count = CFArrayGetCount(found);
            var names = new List<string>();
            for (nint i = 0; i < count; i++)
            {
                // 別的程式可能存過沒有 account 的
                var account = CFDictionaryGetValue(CFArrayGetValueAtIndex(found, i), Account);
                if (account != 0) names.Add(TextOf(account));
            }

            accounts = names;
            return 0;
        }
        finally
        {
            CFRelease(found);
        }
    }

    public string Describe(int status)
    {
        var text = SecCopyErrorMessageString(status, 0);
        if (text == 0) return "沒有說明";

        try
        {
            return TextOf(text);
        }
        finally
        {
            CFRelease(text);
        }
    }

    private static int UpdateAgain(string service, string account, Dictionary change)
    {
        using var query = Query(service, account);
        return SecItemUpdate(query.Pointer, change.Pointer);
    }

    private static Dictionary Query(string service, string? account)
    {
        var query = new Dictionary();
        query.Set(Class, GenericPassword);
        query.SetText(Service, service);
        if (account is not null) query.SetText(Account, account);
        return query;
    }

    private static string TextOf(nint text)
    {
        var characters = new char[(int)CFStringGetLength(text)];
        CFStringGetCharacters(text, new Range(0, characters.Length), characters);
        return new string(characters);
    }

    private static nint Constant(nint library, string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(library, name));

    // 路徑寫死在 /System，不會載入到別人放的同名檔案
    [DllImport(Security, ExactSpelling = true)]
    private static extern int SecItemAdd(nint attributes, nint result);

    [DllImport(Security, ExactSpelling = true)]
    private static extern int SecItemCopyMatching(nint query, out nint result);

    [DllImport(Security, ExactSpelling = true)]
    private static extern int SecItemUpdate(nint query, nint attributesToUpdate);

    [DllImport(Security, ExactSpelling = true)]
    private static extern int SecItemDelete(nint query);

    [DllImport(Security, ExactSpelling = true)]
    private static extern nint SecCopyErrorMessageString(int status, nint reserved);

    [DllImport(CoreFoundation, ExactSpelling = true)]
    private static extern nint CFDataCreateWithBytesNoCopy(nint allocator, byte[] bytes, nint length, nint bytesDeallocator);

    [DllImport(CoreFoundation, ExactSpelling = true)]
    private static extern nint CFDataGetLength(nint data);

    [DllImport(CoreFoundation, ExactSpelling = true)]
    private static extern nint CFDataGetBytePtr(nint data);

    [DllImport(CoreFoundation, ExactSpelling = true)]
    private static extern nint CFArrayGetCount(nint array);

    [DllImport(CoreFoundation, ExactSpelling = true)]
    private static extern nint CFArrayGetValueAtIndex(nint array, nint index);

    [DllImport(CoreFoundation, ExactSpelling = true)]
    private static extern nint CFDictionaryCreateMutable(nint allocator, nint capacity, nint keyCallBacks, nint valueCallBacks);

    [DllImport(CoreFoundation, ExactSpelling = true)]
    private static extern void CFDictionarySetValue(nint dictionary, nint key, nint value);

    [DllImport(CoreFoundation, ExactSpelling = true)]
    private static extern nint CFDictionaryGetValue(nint dictionary, nint key);

    [DllImport(CoreFoundation, ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint CFStringCreateWithCharacters(nint allocator, char[] characters, nint count);

    [DllImport(CoreFoundation, ExactSpelling = true)]
    private static extern nint CFStringGetLength(nint text);

    [DllImport(CoreFoundation, ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern void CFStringGetCharacters(nint text, Range range, [Out] char[] buffer);

    [DllImport(CoreFoundation, ExactSpelling = true)]
    private static extern void CFRelease(nint reference);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Range(nint location, nint length)
    {
        public readonly nint Location = location;
        public readonly nint Length = length;
    }

    // 放進去的東西由 CFDictionary 留著，一起放開
    private sealed class Dictionary : IDisposable
    {
        private static readonly nint KeyCallBacks = NativeLibrary.GetExport(CoreFoundationLibrary, "kCFTypeDictionaryKeyCallBacks");
        private static readonly nint ValueCallBacks = NativeLibrary.GetExport(CoreFoundationLibrary, "kCFTypeDictionaryValueCallBacks");

        public nint Pointer { get; } = CFDictionaryCreateMutable(0, 0, KeyCallBacks, ValueCallBacks);

        public void Set(nint key, nint value) => CFDictionarySetValue(Pointer, key, value);

        public void SetText(nint key, string value)
        {
            var text = CFStringCreateWithCharacters(0, value.ToCharArray(), value.Length);
            Set(key, text);
            CFRelease(text);
        }

        public void Dispose() => CFRelease(Pointer);
    }
}
