namespace SecsGem.Core.Hsms;

/// <summary>
/// HSMS 連線狀態機（SEMI E37）。唯一狀態持有者：所有狀態轉換只發生在此類內。
/// 透過 delegate 執行副作用（送 bytes、計時器、通知、交付資料訊息），不直接持有 TCP/UI。
/// 所有事件由 ConnectionWorker 的單一 reader 事件迴圈序列化呼叫 → 無競態。
/// </summary>
public sealed class HsmsConnectionStateMachine
{
    private const int SelectBusyMaxRetry = 3;

    private HsmsState _state = HsmsState.NotConnected;
    private readonly HsmsOptions _options;
    private uint _nextSystemBytes = 1;
    private int _selectBusyRetryCount;

    private readonly Func<byte[], Task> _sendBytes;
    private readonly Action<TimeoutKind> _startTimer;
    private readonly Action<TimeoutKind> _cancelTimer;
    private readonly Action<string> _log;
    private readonly Action<HsmsState, string> _notifyStateChanged;
    private readonly Func<HsmsMessage, Task> _deliverData;

    public HsmsState State => _state;

    public HsmsConnectionStateMachine(
        HsmsOptions options,
        Func<byte[], Task> sendBytes,
        Action<TimeoutKind> startTimer,
        Action<TimeoutKind> cancelTimer,
        Action<string> log,
        Action<HsmsState, string> notifyStateChanged,
        Func<HsmsMessage, Task> deliverData)
    {
        _options = options;
        _sendBytes = sendBytes;
        _startTimer = startTimer;
        _cancelTimer = cancelTimer;
        _log = log;
        _notifyStateChanged = notifyStateChanged;
        _deliverData = deliverData;
    }

    private uint NextSystemBytes() => _nextSystemBytes++;

    public async Task ProcessAsync(HsmsEvent evt)
    {
        switch (evt)
        {
            case TcpConnectedEvent: await HandleTcpConnectedAsync(); break;
            case TcpDisconnectedEvent e: HandleTcpDisconnected(e.Reason); break;
            case MessageReceivedEvent e: await HandleMessageAsync(e.Message); break;
            case TimeoutFiredEvent e: await HandleTimeoutAsync(e.Kind); break;
            case UserCommandEvent e: await HandleUserCommandAsync(e.Command); break;
        }
    }

    private async Task HandleTcpConnectedAsync()
    {
        if (_state != HsmsState.NotConnected) return;

        TransitionTo(HsmsState.Connected, "TCP 連線建立");
        _startTimer(TimeoutKind.T7);

        if (_options.Mode == ConnectionMode.Active)
        {
            await _sendBytes(HsmsMessageBuilder.BuildSelectReq(NextSystemBytes()));
            _startTimer(TimeoutKind.T6);
        }
    }

    private void HandleTcpDisconnected(Exception? reason)
    {
        if (_state == HsmsState.NotConnected) return;
        CancelAllTimers();
        TransitionTo(HsmsState.NotConnected, reason != null ? $"TCP 斷線：{reason.Message}" : "TCP 斷線");
    }

    private async Task HandleMessageAsync(HsmsMessage message)
    {
        switch (message.SType)
        {
            case 0: await HandleDataAsync(message); break;
            case 1: await HandleSelectReqAsync(message); break;
            case 2: HandleSelectRsp(message); break;
            case 3: await HandleDeselectReqAsync(message); break;
            case 4: HandleDeselectRsp(); break;
            case 5: await HandleLinktestReqAsync(message); break;
            case 6: HandleLinktestRsp(); break;
            case 7: _log($"[WARN] 收到 Reject.req（ref SType/PType={message.HeaderByte2}, reason={message.HeaderByte3}），不回覆以避免 Reject 迴圈"); break;
            case 9: HandleSeparateReq(); break;
            default:
                _log($"[WARN] 未知 SType={message.SType}，回送 Reject.req");
                await _sendBytes(HsmsMessageBuilder.BuildRejectReq(message.SystemBytes, message.SType, reason: 1));
                break;
        }
    }

    private async Task HandleDataAsync(HsmsMessage message)
    {
        if (_state != HsmsState.Selected)
        {
            // SEMI E37：未 Selected 收到資料訊息 → Reject.req（reason 4 = Entity not selected）
            _log($"[WARN] 非 Selected 狀態收到資料訊息 {message.Label}，回送 Reject.req");
            await _sendBytes(HsmsMessageBuilder.BuildRejectReq(message.SystemBytes, 0, reason: 4));
            return;
        }
        await _deliverData(message);
    }

    private async Task HandleSelectReqAsync(HsmsMessage req)
    {
        if (_state != HsmsState.Connected) return;
        _cancelTimer(TimeoutKind.T7);
        await _sendBytes(HsmsMessageBuilder.BuildSelectRsp(req.SystemBytes, selectStatus: 0));
        _selectBusyRetryCount = 0;
        TransitionTo(HsmsState.Selected, "PASSIVE：收到 Select.req，回 Select.rsp(0)");
        _startTimer(TimeoutKind.Linktest);
    }

    private void HandleSelectRsp(HsmsMessage rsp)
    {
        if (_state != HsmsState.Connected) return;
        var selectStatus = rsp.HeaderByte3;
        switch (selectStatus)
        {
            case 0:
                _cancelTimer(TimeoutKind.T6);
                _cancelTimer(TimeoutKind.T7);
                _selectBusyRetryCount = 0;
                TransitionTo(HsmsState.Selected, "ACTIVE：Select.rsp(0)，進入 SELECTED");
                _startTimer(TimeoutKind.Linktest);
                break;
            case 1:
                _cancelTimer(TimeoutKind.T6);
                _selectBusyRetryCount++;
                if (_selectBusyRetryCount >= SelectBusyMaxRetry)
                    ForceDisconnect($"Select busy 達上限 {SelectBusyMaxRetry} 次");
                else
                    ForceDisconnect($"Select busy，等 T5 重連（第 {_selectBusyRetryCount} 次）");
                break;
            default:
                _cancelTimer(TimeoutKind.T6);
                _log($"[ERROR] Select.rsp status={selectStatus}（拒絕），停止重連");
                CancelAllTimers();
                TransitionTo(HsmsState.NotConnected, $"Select 被拒 status={selectStatus}");
                break;
        }
    }

    private async Task HandleDeselectReqAsync(HsmsMessage req)
    {
        if (_state != HsmsState.Selected) return;
        _cancelTimer(TimeoutKind.Linktest);
        await _sendBytes(HsmsMessageBuilder.BuildDeselectRsp(req.SystemBytes, status: 0));
        TransitionTo(HsmsState.Connected, "PASSIVE：收到 Deselect.req，退回 CONNECTED");
        _startTimer(TimeoutKind.T7);
    }

    private void HandleDeselectRsp()
    {
        if (_state != HsmsState.Selected) return;
        _cancelTimer(TimeoutKind.T6);
        _cancelTimer(TimeoutKind.Linktest);
        TransitionTo(HsmsState.Connected, "ACTIVE：Deselect.rsp，退回 CONNECTED");
        _startTimer(TimeoutKind.T7);
    }

    private async Task HandleLinktestReqAsync(HsmsMessage req)
    {
        if (_state != HsmsState.Selected) return;
        await _sendBytes(HsmsMessageBuilder.BuildLinktestRsp(req.SystemBytes));
    }

    private void HandleLinktestRsp()
    {
        if (_state != HsmsState.Selected) return;
        _cancelTimer(TimeoutKind.T6);
    }

    private void HandleSeparateReq()
    {
        _cancelTimer(TimeoutKind.Linktest);
        ForceDisconnect("收到 Separate.req");
    }

    private async Task HandleTimeoutAsync(TimeoutKind kind)
    {
        switch (kind)
        {
            case TimeoutKind.T7:
                ForceDisconnect("T7 逾時（NOT SELECTED）");
                break;
            case TimeoutKind.T6 when _state == HsmsState.Connected:
                ForceDisconnect("T6 逾時（Select 無回應）");
                break;
            case TimeoutKind.T6 when _state == HsmsState.Selected:
                ForceDisconnect("T6 逾時（Linktest 無回應）");
                break;
            case TimeoutKind.Linktest when _state == HsmsState.Selected:
                await _sendBytes(HsmsMessageBuilder.BuildLinktestReq(NextSystemBytes()));
                _startTimer(TimeoutKind.T6);
                break;
        }
    }

    private async Task HandleUserCommandAsync(UserCommandKind command)
    {
        switch (command)
        {
            case UserCommandKind.Disconnect when _state != HsmsState.NotConnected:
                try { await _sendBytes(HsmsMessageBuilder.BuildSeparateReq(NextSystemBytes())); }
                catch { /* best effort */ }
                CancelAllTimers();
                TransitionTo(HsmsState.NotConnected, "主動斷線");
                break;
            case UserCommandKind.SendLinktest when _state == HsmsState.Selected:
                await _sendBytes(HsmsMessageBuilder.BuildLinktestReq(NextSystemBytes()));
                _startTimer(TimeoutKind.T6);
                break;
            case UserCommandKind.SendDeselect when _state == HsmsState.Selected:
                await _sendBytes(HsmsMessageBuilder.BuildDeselectReq(NextSystemBytes()));
                _startTimer(TimeoutKind.T6);
                break;
            case UserCommandKind.SendSeparate when _state != HsmsState.NotConnected:
                await _sendBytes(HsmsMessageBuilder.BuildSeparateReq(NextSystemBytes()));
                CancelAllTimers();
                TransitionTo(HsmsState.NotConnected, "送 Separate.req");
                break;
        }
    }

    private void ForceDisconnect(string reason)
    {
        CancelAllTimers();
        TransitionTo(HsmsState.NotConnected, reason);
    }

    private void CancelAllTimers()
    {
        _cancelTimer(TimeoutKind.T6);
        _cancelTimer(TimeoutKind.T7);
        _cancelTimer(TimeoutKind.Linktest);
        // T5 由 ConnectionWorker 管理
    }

    private void TransitionTo(HsmsState newState, string description)
    {
        _state = newState;
        _log($"[STATE] → {newState}: {description}");
        _notifyStateChanged(newState, description);
    }
}
