namespace SecsGem.Core.Hsms;

/// <summary>
/// HSMS 連線狀態（SEMI E37 狀態機）。
/// 單一 enum 而非 bool 旗標組合，避免產生無效狀態。
/// </summary>
public enum HsmsState
{
    NotConnected,  // TCP 未建立
    Connected,     // TCP 已建立，HSMS 尚未 Select（NOT SELECTED）
    Selected       // HSMS 已 Selected，可收發 SECS-II 資料訊息
}
