using System.Net.Sockets;

namespace SecsGem.Core.Hsms;

/// <summary>
/// 連線建立策略（Strategy Pattern）。Active 主動連線、Passive 監聽接受；
/// 兩者皆產出一個已連線的 TcpClient。失敗時拋例外，呼叫端負責重試。
/// </summary>
public interface IConnectionStrategy : IAsyncDisposable
{
    Task<TcpClient> EstablishAsync(CancellationToken ct);
}
