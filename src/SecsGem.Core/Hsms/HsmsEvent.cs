namespace SecsGem.Core.Hsms;

// ──────────────────────────────────────────────
// 所有事件統一透過 Channel<HsmsEvent> 進入狀態機，
// 確保狀態轉換序列化（單一 reader、無競態）。
// ──────────────────────────────────────────────

public abstract record HsmsEvent;

/// <summary>TCP 連線已建立（Active: ConnectAsync 完成；Passive: AcceptTcpClientAsync 完成）</summary>
public sealed record TcpConnectedEvent : HsmsEvent;

/// <summary>TCP 連線中斷（對方斷線、IOException 或本端主動關閉）</summary>
public sealed record TcpDisconnectedEvent(Exception? Reason = null) : HsmsEvent;

/// <summary>從 TCP stream 成功解析出一個完整 HSMS 訊息</summary>
public sealed record MessageReceivedEvent(HsmsMessage Message) : HsmsEvent;

/// <summary>某個逾時計時器到期</summary>
public sealed record TimeoutFiredEvent(TimeoutKind Kind) : HsmsEvent;

/// <summary>使用者/上層觸發的控制命令</summary>
public sealed record UserCommandEvent(UserCommandKind Command) : HsmsEvent;

public enum UserCommandKind
{
    Connect,
    Disconnect,
    SendLinktest,
    SendDeselect,
    SendSeparate
}
