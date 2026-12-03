using System.Buffers;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;
using DeskKit.Core.Secrets;

namespace DeskKit.Platform;

/// <summary>
/// 把密碼存在 Windows 認證管理員（控制台裡的「認證管理員」），由 Windows 加密，只有存的那個 Windows 帳號讀得到。
/// 程式關掉、電腦重開之後都還在，不會跟著帳號到別台電腦。可以從多個執行緒呼叫。
/// </summary>
/// <remarks>
/// <para>
/// 每一筆在認證管理員裡的名稱是 <c>{appName}/{name}</c>。Windows 比對這個名稱時不分大小寫，
/// 所以 <c>Password</c> 和 <c>password</c> 是同一筆，後寫的會蓋掉先寫的，appName 也一樣。
/// </para>
/// <para>
/// 同一個程序裡的呼叫會排隊，一次做一件。不同的程序之間沒有排隊：兩個程序剛好在同一瞬間寫入或刪除，
/// 就算名稱不同，Windows 也可能回報成功卻漏掉其中一筆。之前就存好的密碼不受影響。
/// 所以不要讓好幾個程序同時改密碼，可以用 <see cref="SingleInstance"/> 確保自己的程式只有一個在執行。
/// </para>
/// <para>
/// 同一個 Windows 帳號執行的其他程式也讀得到，擋不住惡意程式。
/// </para>
/// <para>
/// 不要用認證管理員的畫面或別的程式改密碼，格式和這裡不一樣，讀回來的會是錯的密碼，不會丟例外。再用 <see cref="Write"/> 存一次就好。
/// </para>
/// <para>
/// <see cref="object.ToString"/> 和所有例外都不含密碼。
/// 存取時自己用到的記憶體，用完會清成 0。傳進來和回傳的 <see cref="string"/> 是 .NET 管理的，沒辦法清。
/// </para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsSecretStore : ISecretStore
{
    // Windows 的上限，wincred.h 的 CRED_MAX_CREDENTIAL_BLOB_SIZE
    private const int MaxBytes = 2560;
    private const int NotFound = 1168;

    // 同一個程序裡一次只讓 Windows 做一件事，不管是哪個物件呼叫的。
    // 實際試過：同時寫入和刪除好幾筆時，Windows 偶爾會回報成功，但是密碼沒有存進去
    private static readonly object Gate = new();

    private readonly string _appName;
    private readonly ICredentialApi _windows;

    /// <summary>準備好存取這個程式的密碼，還不會碰到認證管理員。</summary>
    /// <param name="appName">程式的名稱，用來和別的程式分開。Windows 不分大小寫。不能有斜線 <c>/</c>，不然兩個程式可能會用到同一筆。</param>
    /// <exception cref="ArgumentNullException"><paramref name="appName"/> 是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="appName"/> 是空字串，或含有 <c>/</c> 或 NUL 字元。</exception>
    /// <exception cref="PlatformNotSupportedException">作業系統不是 Windows。</exception>
    public WindowsSecretStore(string appName)
        : this(appName, new CredentialApi())
    {
    }

    internal WindowsSecretStore(string appName, ICredentialApi windows)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("WindowsSecretStore 只能在 Windows 使用。");
        ArgumentException.ThrowIfNullOrEmpty(appName);
        if (appName.Contains('/'))
            throw new ArgumentException("appName 不能有斜線「/」，不然兩個程式可能會用到同一筆密碼。", nameof(appName));
        ThrowIfCutOff(appName, nameof(appName));

        _appName = appName;
        _windows = windows;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException"><paramref name="name"/> 含有 NUL 字元。</exception>
    /// <exception cref="Win32Exception">Windows 沒辦法讀取，<see cref="Win32Exception.NativeErrorCode"/> 是 Windows 的錯誤碼。</exception>
    public string? Read(string name)
    {
        var target = TargetFor(name);
        int error;
        nint pointer;
        lock (Gate) error = _windows.Read(target, out pointer);
        if (error == NotFound) return null;
        ThrowIfFailed(error, "讀取", target);

        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            var size = (int)credential.BlobSize;
            // 空的密碼 Windows 可能不給位置，PtrToStringUTF8 會把它變成 null
            if (size == 0) return "";

            try
            {
                return Marshal.PtrToStringUTF8(credential.Blob, size);
            }
            finally
            {
                Marshal.Copy(new byte[size], 0, credential.Blob, size);
            }
        }
        finally
        {
            _windows.Free(pointer);
        }
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException">
    /// <paramref name="value"/> 用 UTF-8 表示超過 2560 bytes，這是 Windows 的上限。或 <paramref name="value"/> 不是正確的文字
    /// （有落單的 surrogate），存進去再讀出來會不一樣。或 <paramref name="name"/> 含有 NUL 字元。原本存的密碼不變。
    /// </exception>
    /// <exception cref="Win32Exception">Windows 沒辦法存入，<see cref="Win32Exception.NativeErrorCode"/> 是 Windows 的錯誤碼。</exception>
    public void Write(string name, string value)
    {
        var target = TargetFor(name);
        ArgumentNullException.ThrowIfNull(value);

        // 每個字元至少 1 byte，先比字元數，很長的文字就不用算
        var size = value.Length > MaxBytes ? value.Length : Encoding.UTF8.GetByteCount(value);
        if (size > MaxBytes)
            throw new ArgumentException($"密碼太長，Windows 認證管理員最多只能存 {MaxBytes} bytes（UTF-8）。", nameof(value));

        // pinned：GC 整理記憶體時會把一般的陣列搬走，在原本的位置留下一份清不掉的密碼
        var secret = GC.AllocateUninitializedArray<byte>(size, pinned: true);
        try
        {
            // 不用會丟例外的編碼方式，它的例外訊息會寫出是哪個字元、在第幾個位置
            if (Utf8.FromUtf16(value, secret, out _, out _, replaceInvalidSequences: false) != OperationStatus.Done)
                throw new ArgumentException("密碼裡有落單的 surrogate，不是正確的文字，沒辦法存。", nameof(value));

            int error;
            lock (Gate) error = _windows.Write(target, secret);
            ThrowIfFailed(error, "存入", target);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException"><paramref name="name"/> 含有 NUL 字元。</exception>
    /// <exception cref="Win32Exception">Windows 沒辦法刪除，<see cref="Win32Exception.NativeErrorCode"/> 是 Windows 的錯誤碼。</exception>
    public void Delete(string name)
    {
        var target = TargetFor(name);
        int error;
        lock (Gate) error = _windows.Delete(target);
        if (error != NotFound) ThrowIfFailed(error, "刪除", target);
    }

    private string TargetFor(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        ThrowIfCutOff(name, nameof(name));
        return $"{_appName}/{name}";
    }

    // Windows 把 NUL 當作名稱的結尾，後面不一樣的名稱會變成同一筆
    private static void ThrowIfCutOff(string value, string paramName)
    {
        if (value.Contains('\0')) throw new ArgumentException($"{paramName} 不能有 NUL 字元。", paramName);
    }

    private static void ThrowIfFailed(int error, string action, string target)
    {
        if (error == 0) return;

        var reason = new Win32Exception(error).Message;
        throw new Win32Exception(error, $"Windows 認證管理員沒辦法{action}「{target}」：{reason}（錯誤碼 {error}）");
    }
}
