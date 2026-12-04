namespace DeskKit.Platform;

/// <summary>檢查要交給 Windows 的文字。</summary>
internal static class NativeText
{
    /// <summary>
    /// 文字裡有 NUL 字元就丟例外。認證管理員和 registry 都把 NUL 當作結尾，後面的內容會不見，兩個不同的名稱就變成同一筆。
    /// </summary>
    public static void ThrowIfCutOff(string value, string paramName)
    {
        if (value.Contains('\0')) throw new ArgumentException($"{paramName} 不能有 NUL 字元。", paramName);
    }
}
