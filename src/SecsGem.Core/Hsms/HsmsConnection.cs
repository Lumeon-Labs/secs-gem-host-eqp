using System.Net.Sockets;
using System.Threading.Channels;

namespace SecsGem.Core.Hsms;

/// <summary>
/// HSMS 連線引擎（生命週期管理器）。
/// - 持有 Channel&lt;HsmsEvent&gt;（所有事件統一入口、單一 reader、序列化）
/// - 管理 TCP 連線、接收迴圈、T5/T6/T7 + Linktest 計時器
/// - 驅動 HsmsConnectionStateMachine、處理自動重連
/// - 提供資料訊息發送（SendDataAsync）與接收事件（DataReceived）
/// 對 UI/CLI/測試以事件對外，不耦合任何前端。
/// </summary>
public sealed class HsmsConnection : IAsyncDisposable
{
    private const int DisconnectGraceSeconds = 2;
    private const int DisposeTimeoutMs = 3000;

    private readonly HsmsOptions _options;
    private readonly IConnectionStrategy _strategy;
    private readonly HsmsMessageParser _parser = new();
    private readonly LinktestTimer _linktestTimer;
    private readonly Channel<HsmsEvent> _eventChannel;
    private readonly HsmsConnectionStateMachine _stateMachine;
    private readonly Dictionary<TimeoutKind, CancellationTokenSource> _timers = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private TcpClient? _tcpClient;
    private NetworkStream? _networkStream;
    private CancellationTokenSource? _workerCts;
    private Task? _eventLoopTask;
    private bool _isRunning;
    private int _retryCount;

    /// <summary>狀態變更（newState, 描述）。</summary>
    public event Action<HsmsState, string>? StateChanged;
    /// <summary>訊息進出日誌（message, isOutbound）。</summary>
    public event Action<HsmsMessage, bool>? MessageLogged;
    /// <summary>純文字日誌行。</summary>
    public event Action<string>? Log;
    /// <summary>收到 SECS-II 資料訊息（SType=0，且已 Selected）。</summary>
    public event Action<HsmsMessage>? DataReceived;

    public HsmsState State => _stateMachine.State;
    public HsmsOptions Options => _options;

    public HsmsConnection(HsmsOptions options)
    {
        _options = options.Clone();

        _strategy = _options.Mode == ConnectionMode.Active
            ? new ActiveConnectionStrategy(_options)
            : new PassiveConnectionStrategy(_options);

        _eventChannel = Channel.CreateUnbounded<HsmsEvent>(
            new UnboundedChannelOptions { SingleWriter = false, SingleReader = true });

        _linktestTimer = new LinktestTimer(() => PostEvent(new TimeoutFiredEvent(TimeoutKind.Linktest)));

        _stateMachine = new HsmsConnectionStateMachine(
            _options,
            sendBytes: SendBytesAsync,
            startTimer: StartTimer,
            cancelTimer: CancelTimer,
            log: line => Log?.Invoke(line),
            notifyStateChanged: OnStateMachineStateChanged,
            deliverData: msg => { DataReceived?.Invoke(msg); return Task.CompletedTask; });
    }

    // ── 公開介面 ──

    public void Connect()
    {
        if (_isRunning) return;
        _isRunning = true;
        _retryCount = 0;
        if (_workerCts == null)
        {
            _workerCts = new CancellationTokenSource();
            // 以 Task.Run 將事件迴圈放到 threadpool，避免捕捉呼叫端的 SynchronizationContext
            // （例如 Blazor 電路的單執行緒 context 會與 UI 渲染互相餓死，導致 Select.rsp 無法處理）。
            _eventLoopTask = Task.Run(() => RunEventLoopAsync(_workerCts.Token));
        }
        PostEvent(new UserCommandEvent(UserCommandKind.Connect));
    }

    public void Disconnect()
    {
        _isRunning = false;
        PostEvent(new UserCommandEvent(UserCommandKind.Disconnect));
        _workerCts?.CancelAfter(TimeSpan.FromSeconds(DisconnectGraceSeconds));
    }

    public void SendLinktest() => PostEvent(new UserCommandEvent(UserCommandKind.SendLinktest));
    public void SendDeselect() => PostEvent(new UserCommandEvent(UserCommandKind.SendDeselect));
    public void SendSeparate() => PostEvent(new UserCommandEvent(UserCommandKind.SendSeparate));

    /// <summary>發送已組好的 SECS-II 資料 frame（需處於 SELECTED）。供 Session 層呼叫。</summary>
    public async Task SendDataAsync(byte[] frame)
    {
        if (State != HsmsState.Selected)
            throw new InvalidOperationException("尚未 Selected，無法發送資料訊息");
        await SendBytesAsync(frame);
    }

    // ── 事件迴圈（單 reader）──

    private async Task RunEventLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var evt in _eventChannel.Reader.ReadAllAsync(ct))
            {
                if (evt is UserCommandEvent { Command: UserCommandKind.Connect })
                {
                    await EstablishConnectionAsync(ct);
                    continue;
                }
                if (evt is UserCommandEvent { Command: UserCommandKind.Disconnect })
                {
                    await _stateMachine.ProcessAsync(evt);
                    CloseConnection();
                    continue;
                }
                await _stateMachine.ProcessAsync(evt);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log?.Invoke($"[FATAL] 事件迴圈異常：{ex.Message}");
        }
        finally
        {
            CloseConnection();
        }
    }

    private async Task EstablishConnectionAsync(CancellationToken ct)
    {
        if (!_isRunning) return;
        if (_options.MaxRetry > 0 && _retryCount >= _options.MaxRetry)
        {
            Log?.Invoke($"[ERROR] 已達最大重試 {_options.MaxRetry}，停止");
            _isRunning = false;
            return;
        }

        try
        {
            var modeStr = _options.Mode == ConnectionMode.Active
                ? $"連線至 {_options.Host}:{_options.Port}"
                : $"監聽 Port {_options.Port}";
            Log?.Invoke($"[INFO] {modeStr}（嘗試 #{_retryCount + 1}）...");

            _tcpClient = await _strategy.EstablishAsync(ct);
            _networkStream = _tcpClient.GetStream();
            _retryCount = 0;

            // 必須先入列 TcpConnected 再啟動接收迴圈：否則對方若已把 Select.req 送進 socket 緩衝，
            // 接收迴圈會同步讀出並先入列 MessageReceived，導致狀態機在 NotConnected 狀態丟棄 Select.req。
            PostEvent(new TcpConnectedEvent());
            _ = Task.Run(() => RunReceiveLoopAsync(_networkStream, ct));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _retryCount++;
            Log?.Invoke($"[ERROR] 連線失敗（第 {_retryCount} 次）：{ex.Message}");
            if (_options.MaxRetry > 0 && _retryCount >= _options.MaxRetry)
            {
                _isRunning = false;
                return;
            }
            Log?.Invoke($"[INFO] 等待 T5={_options.T5Seconds}s 後重試...");
            StartTimer(TimeoutKind.T5);
        }
    }

    private async Task RunReceiveLoopAsync(NetworkStream stream, CancellationToken ct)
    {
        try
        {
            var t8 = TimeSpan.FromSeconds(_options.T8Seconds);
            while (!ct.IsCancellationRequested)
            {
                var message = await _parser.ReadMessageAsync(stream, t8, ct);
                MessageLogged?.Invoke(message, false);
                PostEvent(new MessageReceivedEvent(message));
            }
        }
        catch (TimeoutException ex)
        {
            Log?.Invoke($"[WARN] T8 逾時：{ex.Message}");
            PostEvent(new TcpDisconnectedEvent(ex));
        }
        catch (InvalidDataException ex)
        {
            Log?.Invoke($"[ERROR] 訊息格式錯誤：{ex.Message}，斷線");
            PostEvent(new TcpDisconnectedEvent(ex));
        }
        catch (IOException ex)
        {
            PostEvent(new TcpDisconnectedEvent(ex));
        }
        catch (ObjectDisposedException) { }
        catch (OperationCanceledException) { }
    }

    private void OnStateMachineStateChanged(HsmsState newState, string description)
    {
        StateChanged?.Invoke(newState, description);

        if (newState != HsmsState.NotConnected) return;

        CloseConnection();
        if (!_isRunning) return;

        if (_options.Mode == ConnectionMode.Active)
            StartTimer(TimeoutKind.T5);                                  // 等 T5 後重連
        else
            PostEvent(new UserCommandEvent(UserCommandKind.Connect));    // Passive 立即回監聽
    }

    private async Task SendBytesAsync(byte[] data)
    {
        var stream = _networkStream;
        if (stream == null) return;
        await _sendLock.WaitAsync();
        try
        {
            await stream.WriteAsync(data);
            MessageLogged?.Invoke(ParseFrameForLog(data), true);
        }
        catch (Exception ex)
        {
            Log?.Invoke($"[ERROR] 傳送失敗：{ex.Message}");
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private static HsmsMessage ParseFrameForLog(byte[] frame)
    {
        if (frame.Length < 14) return new HsmsMessage { RawFrame = frame };
        var bodyLen = frame.Length - 14;
        return new HsmsMessage
        {
            SessionId = (ushort)((frame[4] << 8) | frame[5]),
            HeaderByte2 = frame[6],
            HeaderByte3 = frame[7],
            PType = frame[8],
            SType = frame[9],
            SystemBytes = (uint)((frame[10] << 24) | (frame[11] << 16) | (frame[12] << 8) | frame[13]),
            Body = bodyLen > 0 ? frame[14..] : Array.Empty<byte>(),
            RawFrame = frame
        };
    }

    // ── 計時器 ──

    private void StartTimer(TimeoutKind kind)
    {
        if (kind == TimeoutKind.Linktest)
        {
            _linktestTimer.Start(TimeSpan.FromSeconds(_options.LinktestIntervalSeconds));
            return;
        }

        CancelTimer(kind);
        var delay = kind switch
        {
            TimeoutKind.T5 => TimeSpan.FromSeconds(_options.T5Seconds),
            TimeoutKind.T6 => TimeSpan.FromSeconds(_options.T6Seconds),
            TimeoutKind.T7 => TimeSpan.FromSeconds(_options.T7Seconds),
            _ => TimeSpan.FromSeconds(5)
        };

        var cts = new CancellationTokenSource();
        _timers[kind] = cts;
        var token = cts.Token;
        _ = Task.Delay(delay, token).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            if (kind == TimeoutKind.T5)
                PostEvent(new UserCommandEvent(UserCommandKind.Connect));
            else
                PostEvent(new TimeoutFiredEvent(kind));
        }, TaskScheduler.Default);
    }

    private void CancelTimer(TimeoutKind kind)
    {
        if (kind == TimeoutKind.Linktest)
        {
            _linktestTimer.Stop();
            return;
        }
        if (_timers.TryGetValue(kind, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
            _timers.Remove(kind);
        }
    }

    private void CloseConnection()
    {
        _linktestTimer.Stop();
        CancelTimer(TimeoutKind.T6);
        CancelTimer(TimeoutKind.T7);
        // 不取消 T5（代表重連等待）
        _networkStream?.Dispose();
        _tcpClient?.Dispose();
        _networkStream = null;
        _tcpClient = null;
    }

    private void PostEvent(HsmsEvent evt) => _eventChannel.Writer.TryWrite(evt);

    public async ValueTask DisposeAsync()
    {
        _isRunning = false;
        _workerCts?.Cancel();
        if (_eventLoopTask != null)
            await Task.WhenAny(_eventLoopTask, Task.Delay(DisposeTimeoutMs));
        CloseConnection();
        CancelTimer(TimeoutKind.T5);
        _linktestTimer.Dispose();
        _sendLock.Dispose();
        _workerCts?.Dispose();
        _workerCts = null;
        await _strategy.DisposeAsync();
    }
}
