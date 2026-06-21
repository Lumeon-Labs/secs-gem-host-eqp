using System.Collections.Concurrent;
using SecsGem.Core.Hsms;
using SecsGem.Core.Messages;
using SecsGem.Core.Secs2;

namespace SecsGem.Core.Session;

public enum SecsRole { Equipment, Host }

/// <summary>
/// SECS-II 會話層：包裝 HsmsConnection，提供 SxFy 訊息收發與 T3 reply 交易管理。
/// - SendAsync：送出不等待回覆。
/// - SendAndWaitAsync：送出 primary 並等待對應 secondary（依 SystemBytes 對應），逾時拋 TimeoutException（T3）。
/// - ReplyAsync：以相同 SystemBytes 回覆收到的 primary。
/// - PrimaryReceived：收到對方 primary（請求）時觸發，上層（GEM handler）負責回覆。
/// </summary>
public sealed class SecsSession : IAsyncDisposable
{
    private readonly HsmsConnection _conn;
    private readonly ConcurrentDictionary<uint, TaskCompletionSource<SecsMessage>> _pending = new();
    private int _sysBytes;

    public SecsRole Role { get; }
    public HsmsState State => _conn.State;
    public HsmsConnection Connection => _conn;
    public HsmsOptions Options => _conn.Options;

    public event Action<SecsMessage>? PrimaryReceived;
    public event Action<SecsMessage>? SecondaryReceived;
    public event Action<HsmsState, string>? StateChanged;
    public event Action<string>? Log;
    public event Action<HsmsMessage, bool>? MessageLogged;

    /// <summary>SECS-II body 解碼失敗（供上層送 S9F7 Illegal Data）。帶 10-byte MHEAD。</summary>
    public event Action<byte[]>? DecodeFailed;

    public SecsSession(HsmsOptions options, SecsRole role)
    {
        Role = role;
        _conn = new HsmsConnection(options);
        _conn.StateChanged += OnConnectionStateChanged;
        _conn.Log += l => Log?.Invoke(l);
        _conn.MessageLogged += (m, o) => MessageLogged?.Invoke(m, o);
        _conn.DataReceived += OnData;
    }

    public void Connect() => _conn.Connect();
    public void Disconnect() => _conn.Disconnect();

    private void OnConnectionStateChanged(HsmsState state, string description)
    {
        StateChanged?.Invoke(state, description);
        // 連線中斷時，未完成交易立即失敗（不必苦等到 T3）；斷線後也不可能再收到回覆。
        if (state == HsmsState.NotConnected && !_pending.IsEmpty)
        {
            foreach (var key in _pending.Keys.ToArray())
                if (_pending.TryRemove(key, out var tcs))
                    tcs.TrySetException(new IOException($"連線中斷，交易取消：{description}"));
        }
    }

    private uint NextSystemBytes() => (uint)Interlocked.Increment(ref _sysBytes);

    /// <summary>送出訊息，不等待回覆（W-bit=0 或不關心回覆時用）。</summary>
    public async Task SendAsync(SecsMessage msg)
    {
        if (msg.SystemBytes == 0) msg.SystemBytes = NextSystemBytes();
        await _conn.SendDataAsync(ToFrame(msg));
    }

    /// <summary>送出 primary 並等待 secondary，逾時（T3）拋 TimeoutException。</summary>
    public async Task<SecsMessage> SendAndWaitAsync(SecsMessage msg, CancellationToken ct = default)
    {
        msg.SystemBytes = NextSystemBytes();
        var tcs = new TaskCompletionSource<SecsMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[msg.SystemBytes] = tcs;
        try
        {
            await _conn.SendDataAsync(ToFrame(msg));

            var t3 = TimeSpan.FromSeconds(Options.T3Seconds);
            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var winner = await Task.WhenAny(tcs.Task, Task.Delay(t3, delayCts.Token));
            if (winner != tcs.Task)
                throw new TimeoutException($"T3 reply timeout：{msg.Sxfy} 等待回覆逾時（{Options.T3Seconds}s）");
            delayCts.Cancel();
            return await tcs.Task;
        }
        finally
        {
            _pending.TryRemove(msg.SystemBytes, out _);
        }
    }

    /// <summary>以相同 SystemBytes 回覆收到的 primary。</summary>
    public Task ReplyAsync(SecsMessage primary, int function, SecsItem? body)
    {
        var reply = new SecsMessage(primary.Stream, function, false, body, primary.DeviceId)
        {
            SystemBytes = primary.SystemBytes
        };
        return _conn.SendDataAsync(ToFrame(reply));
    }

    private byte[] ToFrame(SecsMessage m)
    {
        var body = Secs2Codec.Encode(m.Root);
        var deviceId = m.DeviceId != 0 ? m.DeviceId : Options.DeviceId;
        return HsmsMessageBuilder.BuildDataFrame(deviceId, (byte)m.Stream, (byte)m.Function, m.ReplyExpected, m.SystemBytes, body);
    }

    private void OnData(HsmsMessage hm)
    {
        SecsItem? root;
        try
        {
            root = Secs2Codec.Decode(hm.Body);
        }
        catch (Exception ex)
        {
            Log?.Invoke($"[ERROR] SECS-II 解碼失敗 {hm.Label}：{ex.Message}");
            var hdr = hm.RawFrame.Length >= 14 ? hm.RawFrame[4..14] : Array.Empty<byte>();
            DecodeFailed?.Invoke(hdr);
            return;
        }

        var header = hm.RawFrame.Length >= 14 ? hm.RawFrame[4..14] : Array.Empty<byte>();
        var msg = new SecsMessage(hm.Stream, hm.Function, hm.WBit, root, hm.SessionId)
        {
            SystemBytes = hm.SystemBytes,
            Header = header
        };

        // secondary（偶數 function）且有對應 pending 交易 → 視為回覆
        if (msg.IsSecondary && _pending.TryRemove(msg.SystemBytes, out var tcs))
        {
            SecondaryReceived?.Invoke(msg);
            tcs.TrySetResult(msg);
            return;
        }

        // 其餘（primary 請求，或無對應的 secondary）交給上層
        PrimaryReceived?.Invoke(msg);
    }

    public ValueTask DisposeAsync() => _conn.DisposeAsync();
}
