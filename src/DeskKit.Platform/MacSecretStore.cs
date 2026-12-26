using System.Buffers;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;
using DeskKit.Core.Secrets;

namespace DeskKit.Platform;

/// <summary>
/// 把密碼存進 macOS 的鑰匙圈，只有目前的使用者讀得到。在「鑰匙圈存取」裡看得到，種類是「應用程式密碼」，名稱是程式的名稱。
/// </summary>
/// <remarks>
/// <para>
/// macOS 照程式的簽章認得是誰存的。別的程式要讀，macOS 會先問使用者。
/// 自己的程式換了簽章也一樣會問，所以每一版都要用同一張憑證簽章。沒有簽章，或只用臨時簽章（ad-hoc）的話，每次更新之後每一筆密碼都會問一次。
/// </para>
/// <para>名稱分大小寫，和 Windows 不一樣。</para>
/// <para>鑰匙圈不能用，或使用者沒有允許時，丟 <see cref="IOException"/>，<see cref="Exception.HResult"/> 是 macOS 的錯誤碼。訊息不會有密碼。</para>
/// </remarks>
[SupportedOSPlatform("macos")]
public sealed class MacSecretStore : ISecretStore
{
    private const int UserCanceled = -128;
    private const int AuthFailed = -25293;
    private const int InteractionNotAllowed = -25308;

    private readonly string _appName;
    private readonly IKeychain _keychain;

    /// <summary>建立時不會存取鑰匙圈。</summary>
    /// <param name="appName">程式的名稱，用來和其他程式的密碼分開。發布之後不要改，改了就讀不到原本的密碼。</param>
    /// <exception cref="PlatformNotSupportedException">作業系統不是 macOS。</exception>
    /// <exception cref="ArgumentException"><paramref name="appName"/> 是空的，或含有 NUL 字元。</exception>
    public MacSecretStore(string appName)
        : this(appName, OperatingSystem.IsMacOS() ? new Keychain() : throw new PlatformNotSupportedException("MacSecretStore 只能在 macOS 使用。"))
    {
    }

    internal MacSecretStore(string appName, IKeychain keychain)
    {
        ArgumentException.ThrowIfNullOrEmpty(appName);
        NativeText.ThrowIfCutOff(appName, nameof(appName));

        _appName = appName;
        _keychain = keychain;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException"><paramref name="name"/> 含有 NUL 字元。</exception>
    /// <exception cref="IOException">鑰匙圈沒辦法讀取，或使用者沒有允許。</exception>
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
    /// <paramref name="value"/> 不是正確的文字（有落單的 surrogate），存進去再讀出來會不一樣。或 <paramref name="name"/> 含有 NUL 字元。原本存的密碼不變。
    /// </exception>
    /// <exception cref="IOException">鑰匙圈沒辦法存入，或使用者沒有允許。</exception>
    public void Write(string name, string value)
    {
        Check(name, nameof(name));
        ArgumentNullException.ThrowIfNull(value);

        // pinned：GC 整理記憶體時會把一般的陣列搬走，在原本的位置留下一份清不掉的密碼
        var secret = GC.AllocateUninitializedArray<byte>(Encoding.UTF8.GetByteCount(value), pinned: true);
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
    /// <exception cref="ArgumentException"><paramref name="name"/> 含有 NUL 字元。</exception>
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
    }

    private void ThrowIfFailed(int status, string action, string name)
    {
        if (status == 0) return;

        var hint = status is UserCanceled or AuthFailed or InteractionNotAllowed ? "macOS 問能不能使用鑰匙圈時，請按「永遠允許」。" : "";
        throw new IOException($"鑰匙圈沒辦法{action}「{_appName}」的「{name}」：{_keychain.Describe(status)}（錯誤碼 {status}）。{hint}", status);
    }
}
