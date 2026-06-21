namespace SecsGem.Core.Hsms;

/// <summary>
/// HSMS 連線層計時器種類（SEMI E37）。
/// T3（reply timeout）為「每筆交易」層級，由 Session 層的交易管理器處理，不在此列舉。
/// </summary>
public enum TimeoutKind
{
    T5,       // Connect separation：斷線後等待重連
    T6,       // Control transaction timeout：等待 Select/Linktest/Deselect 回應
    T7,       // NOT SELECTED timeout：TCP 連上後必須在此時間內完成 Select
    Linktest  // Linktest 週期：進入 SELECTED 後啟動
}
