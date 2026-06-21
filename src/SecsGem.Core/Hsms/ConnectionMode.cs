namespace SecsGem.Core.Hsms;

/// <summary>
/// HSMS 連線角色（SEMI E37）。
/// Active：主動建立 TCP 連線並送 Select.req（通常為 Host）。
/// Passive：監聽 Port，等待對方連入並回應 Select.req（通常為 Equipment）。
/// </summary>
public enum ConnectionMode
{
    Active,
    Passive
}
