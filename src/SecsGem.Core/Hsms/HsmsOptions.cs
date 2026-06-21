namespace SecsGem.Core.Hsms;

/// <summary>
/// HSMS 連線設定（SEMI E37 逾時參數組 + SECS-II Device ID）。
/// </summary>
public sealed class HsmsOptions
{
    public string ProfileName { get; set; } = "Default";
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 5000;
    public ConnectionMode Mode { get; set; } = ConnectionMode.Active;

    /// <summary>SECS-II Device ID（資料訊息 header 的 SessionID 欄位）。</summary>
    public ushort DeviceId { get; set; } = 0;

    // SEMI E37 逾時參數（秒）
    public int T3Seconds { get; set; } = 45;  // Reply timeout（Session 層交易管理器使用）
    public int T5Seconds { get; set; } = 10;  // Connect separation timeout
    public int T6Seconds { get; set; } = 5;   // Control transaction timeout
    public int T7Seconds { get; set; } = 10;  // NOT SELECTED timeout
    public int T8Seconds { get; set; } = 5;   // Network intercharacter timeout

    public int LinktestIntervalSeconds { get; set; } = 5;
    public int MaxRetry { get; set; } = 0;     // 0 = 無限重試

    public HsmsOptions Clone() => (HsmsOptions)MemberwiseClone();
}
