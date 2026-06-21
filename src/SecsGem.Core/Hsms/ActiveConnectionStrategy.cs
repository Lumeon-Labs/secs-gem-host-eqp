using System.Net.Sockets;

namespace SecsGem.Core.Hsms;

/// <summary>ACTIVE 模式：主動向目標 Host:Port 建立 TCP 連線。</summary>
public sealed class ActiveConnectionStrategy : IConnectionStrategy
{
    private readonly HsmsOptions _options;
    private TcpClient? _client;

    public ActiveConnectionStrategy(HsmsOptions options) => _options = options;

    public async Task<TcpClient> EstablishAsync(CancellationToken ct)
    {
        _client?.Dispose();
        _client = new TcpClient();
        await _client.ConnectAsync(_options.Host, _options.Port, ct);
        _client.NoDelay = true;
        return _client;
    }

    public ValueTask DisposeAsync()
    {
        _client?.Dispose();
        return ValueTask.CompletedTask;
    }
}
