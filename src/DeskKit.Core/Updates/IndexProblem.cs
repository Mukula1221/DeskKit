namespace DeskKit.Core.Updates;

/// <summary>簽過名的索引為什麼不能用。</summary>
public enum IndexProblem
{
    /// <summary>簽章不對，或內容的格式不對。兩種都當成不是維護者發的。</summary>
    BadSignature,

    /// <summary>簽章對，但索引是比較新的格式，要先更新程式。</summary>
    NewerFormat,
}
