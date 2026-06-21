using System.Net;
using System.Net.Sockets;

namespace SecsGem.Core.Hsms;

/// <summary>
/// PASSIVE 模式：監聽指定 Port，接受第一個 TCP 連線後回傳（HSMS-SS 單 Session 模型）。
/// </summary>
public sealed class PassiveConnectionStrategy : IConnectionStrategy
{
    private readonly HsmsOptions _options;
    private TcpListener? _listener;

    public PassiveConnectionStrategy(HsmsOptions options) => _options = options;

    public async Task<TcpClient> EstablishAsync(CancellationToken ct)
    {
        var bindIp = string.IsNullOrWhiteSpace(_options.Host) || _options.Host is "0.0.0.0" or "127.0.0.1"
            ? (_options.Host == "127.0.0.1" ? IPAddress.Loopback : IPAddress.Any)
            : IPAddress.Parse(_options.Host);

        _listener?.Stop();
        _listener = new TcpListener(bindIp, _options.Port);
        _listener.Start();

        try
        {
            var client = await _listener.AcceptTcpClientAsync(ct);
            client.NoDelay = true;
            return client;
        }
        finally
        {
            _listener.Stop();
        }
    }

    public ValueTask DisposeAsync()
    {
        _listener?.Stop();
        return ValueTask.CompletedTask;
    }
}
