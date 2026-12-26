using System.Buffers;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;
using DeskKit.Core.Secrets;

namespace DeskKit.Platform;

/// <summary>
/// 把密碼存進 macOS 的登入鑰匙圈，只有目前的使用者讀得到。在「鑰匙圈存取」裡看得到，種類是「應用程式密碼」，名稱是程式的名稱，內容是 Base64。
/// </summary>
/// <remarks>
/// <para>
/// 和 Windows 的認證管理員一樣，同一個使用者執行的其他程式也讀得到，擋不住惡意程式。用 macOS 內建的 <c>security</c> 指令存，
/// 所以程式更新、換簽章之後照樣讀得到，macOS 不會跳視窗問使用者。
/// </para>
/// <para>名稱分大小寫，和 Windows 不一樣。</para>
/// <para>鑰匙圈不能用，或鎖住時使用者沒有解鎖，丟 <see cref="IOException"/>，<see cref="Exception.HResult"/> 是 macOS 的錯誤碼。訊息不會有密碼。</para>
/// </remarks>
[SupportedOSPlatform("macos")]
public sealed class MacSecretStore : ISecretStore
{
    private const int UserCanceled = -128;
    private const int AuthFailed = -25293;
    private const int InteractionNotAllowed = -25308;

    // Windows 認證管理員的上限。security 指令的一行也只放得下這麼多
    private const int MaxBytes = 2560;

    private readonly string _appName;
    private readonly IKeychain _keychain;

    /// <summary>建立時不會存取鑰匙圈。</summary>
    /// <param name="appName">程式的名稱，用來和其他程式的密碼分開。發布之後不要改，改了就讀不到原本的密碼。</param>
    /// <exception cref="PlatformNotSupportedException">作業系統不是 macOS。</exception>
    /// <exception cref="ArgumentException"><paramref name="appName"/> 是空的，或含有 NUL 字元或換行。</exception>
    public MacSecretStore(string appName)
        : this(appName, OperatingSystem.IsMacOS() ? new Keychain() : throw new PlatformNotSupportedException("MacSecretStore 只能在 macOS 使用。"))
    {
    }

    internal MacSecretStore(string appName, IKeychain keychain)
    {
        ArgumentException.ThrowIfNullOrEmpty(appName);
        Check(appName, nameof(appName));

        _appName = appName;
        _keychain = keychain;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException"><paramref name="name"/> 含有 NUL 字元或換行。</exception>
    /// <exception cref="IOException">鑰匙圈沒辦法讀取。</exception>
    public string? Read(string name)
    {
        Check(name, nameof(name));
        var status = _keychain.Read(_appName, name, out var secret);
        if (status == Keychain.NotFound) return null;
        ThrowIfFailed(status, "讀取", name);

        try
        {
            return Encoding.UTF8.GetString(secret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException">
    /// <paramref name="value"/> 用 UTF-8 表示超過 2560 bytes，和 Windows 的上限一樣。或 <paramref name="value"/> 不是正確的文字（有落單的 surrogate），
    /// 存進去再讀出來會不一樣。或 <paramref name="name"/> 含有 NUL 字元或換行，或太長。原本存的密碼不變。
    /// </exception>
    /// <exception cref="IOException">鑰匙圈沒辦法存入。</exception>
    public void Write(string name, string value)
    {
        Check(name, nameof(name));
        ArgumentNullException.ThrowIfNull(value);

        // 每個字元至少 1 byte，字元數就超過的話，不用整個算完
        var size = value.Length > MaxBytes ? value.Length : Encoding.UTF8.GetByteCount(value);
        if (size > MaxBytes) throw new ArgumentException($"密碼太長，最多只能存 {MaxBytes} bytes（UTF-8）。", nameof(value));

        // pinned：GC 整理記憶體時會把一般的陣列搬走，在原本的位置留下一份清不掉的密碼
        var secret = GC.AllocateUninitializedArray<byte>(size, pinned: true);
        try
        {
            // 不用會丟例外的編碼方式，它的例外訊息會寫出是哪個字元、在第幾個位置
            if (Utf8.FromUtf16(value, secret, out _, out _, replaceInvalidSequences: false) != OperationStatus.Done)
                throw new ArgumentException("密碼裡有落單的 surrogate，不是正確的文字，沒辦法存。", nameof(value));

            ThrowIfFailed(_keychain.Write(_appName, name, secret), "存入", name);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException"><paramref name="name"/> 含有 NUL 字元或換行。</exception>
    /// <exception cref="IOException">鑰匙圈沒辦法刪除。</exception>
    public void Delete(string name)
    {
        Check(name, nameof(name));
        var status = _keychain.Delete(_appName, name);
        if (status != Keychain.NotFound) ThrowIfFailed(status, "刪除", name);
    }

    /// <inheritdoc />
    /// <remarks>名稱分大小寫。中途失敗的話，前面的已經刪掉了，可以再呼叫一次。</remarks>
    /// <exception cref="IOException">鑰匙圈沒辦法列出或刪除。</exception>
    public void DeleteStartingWith(string prefix)
    {
        Check(prefix, nameof(prefix));
        if (prefix.Length == 0) throw new ArgumentException("開頭不能是空的，會刪光全部的密碼。", nameof(prefix));
        if (prefix.Contains('*')) throw new ArgumentException("開頭不能有 *，在 Windows 上是萬用字元。", nameof(prefix));

        var status = _keychain.List(_appName, out var names);
        if (status == Keychain.NotFound) return;
        ThrowIfFailed(status, "列出", prefix);
        foreach (var name in names.Where(name => name.StartsWith(prefix, StringComparison.Ordinal))) Delete(name);
    }

    /// <summary>不會顯示密碼。</summary>
    /// <returns>類別和程式的名稱。</returns>
    public override string ToString() => $"MacSecretStore（{_appName}）";

    private static void Check(string text, string parameter)
    {
        ArgumentNullException.ThrowIfNull(text, parameter);
        NativeText.ThrowIfCutOff(text, parameter);
        if (text.Contains('\n')) throw new ArgumentException("名稱不能換行。", parameter);
    }

    private void ThrowIfFailed(int status, string action, string name)
    {
        if (status == 0) return;

        var hint = status is UserCanceled or AuthFailed or InteractionNotAllowed ? "「登入」鑰匙圈可能鎖住了，請打開「鑰匙圈存取」解鎖。" : "";
        throw new IOException($"鑰匙圈沒辦法{action}「{_appName}」的「{name}」：{_keychain.Describe(status)}（錯誤碼 {status}）。{hint}", status);
    }
}
