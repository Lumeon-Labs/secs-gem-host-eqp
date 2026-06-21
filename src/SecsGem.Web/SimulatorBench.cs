using SecsGem.Core.Gem;
using SecsGem.Core.Hsms;
using SecsGem.Core.Messages;
using SecsGem.Core.Secs2;
using SecsGem.Core.Session;

namespace SecsGem.Web;

public sealed record TraceLine(int Seq, string Time, string Dir, string Label, string Hex);

/// <summary>
/// 展示用工作台：在進程內以真實 TCP loopback 同時拉起 EQP(passive)+Host(active)，
/// 供 Web UI 一鍵驅動 GEM 對話並即時觀察訊息追蹤與狀態。
/// </summary>
public sealed class SimulatorBench : IAsyncDisposable
{
    private static int _portSeq = 7100;

    private SecsSession? _eqp;
    private SecsSession? _host;
    private GemEquipmentHandler? _eq;
    private EquipmentModel _model = new();
    private int _seq;

    private readonly object _traceLock = new();
    private readonly List<TraceLine> _trace = new();

    /// <summary>取得目前訊息追蹤的執行緒安全快照（供 UI 渲染，避免邊讀邊寫競態）。</summary>
    public TraceLine[] TraceSnapshot() { lock (_traceLock) return _trace.ToArray(); }
    public int TraceCount { get { lock (_traceLock) return _trace.Count; } }

    public int Port { get; private set; }
    public bool Started { get; private set; }

    public string EqpState => _eqp?.State.ToString() ?? "-";
    public string HostState => _host?.State.ToString() ?? "-";
    public string ControlState => _model.ControlState.ToString();
    public string CommState => _model.CommunicationState.ToString();

    /// <summary>UI 重繪通知。</summary>
    public event Action? OnChange;

    public async Task StartAsync()
    {
        if (Started) return;
        Port = Interlocked.Increment(ref _portSeq);
        _model = DemoModel();

        _eqp = new SecsSession(Opt(ConnectionMode.Passive, Port), SecsRole.Equipment);
        _eq = new GemEquipmentHandler(_eqp, _model);
        _host = new SecsSession(Opt(ConnectionMode.Active, Port), SecsRole.Host);
        var hostH = new GemHostHandler(_host);

        _host.MessageLogged += (m, outbound) => Add(outbound ? "H→E" : "E→H", m.Label, m.ToHexString());
        hostH.EventReportReceived += (c, _) => AddInfo($"主機收到事件報表 CEID={c}");
        hostH.AlarmReceived += (a, s, t) => AddInfo($"主機收到警報 ALID={a} set={s} [{t}]");

        _eqp.Connect();
        await Task.Delay(150);
        _host.Connect();
        for (var i = 0; i < 200 && !(EqpState == "Selected" && HostState == "Selected"); i++)
            await Task.Delay(20);

        Started = true;
        Raise();
    }

    // ── Host 動作 ──
    public Task EstablishAsync() => Send(new SecsMessage(1, 13, true, SecsItem.L()));
    public Task AreYouThereAsync() => Send(new SecsMessage(1, 1, true));
    public Task ReadStatusAsync() => Send(new SecsMessage(1, 3, true, SecsItem.L(SecsItem.U4(1), SecsItem.U4(2))));
    public Task ReadConstantsAsync() => Send(new SecsMessage(2, 13, true, SecsItem.L(SecsItem.U4(1))));
    public Task GoOnlineAsync() => Send(new SecsMessage(1, 17, true));
    public Task GoOfflineAsync() => Send(new SecsMessage(1, 15, true));
    public Task HostCommandAsync() => Send(new SecsMessage(2, 41, true, SecsItem.L(SecsItem.A("START"), SecsItem.L())));

    // ── EQP 主動 ──
    public async Task TriggerEventAsync()
    {
        if (_eq != null) await _eq.TriggerEventAsync(101);
        Raise();
    }

    public async Task FireAlarmAsync()
    {
        if (_eq != null) await _eq.SendAlarmAsync(5, true);
        Raise();
    }

    private async Task Send(SecsMessage msg)
    {
        if (_host is null || _host.State != HsmsState.Selected) { AddInfo("尚未連線，略過"); return; }
        try
        {
            if (msg.ReplyExpected) await _host.SendAndWaitAsync(msg);
            else await _host.SendAsync(msg);
        }
        catch (Exception ex) { AddInfo($"錯誤：{ex.Message}"); }
        Raise();
    }

    private void Add(string dir, string label, string hex)
    {
        lock (_traceLock)
        {
            _trace.Add(new TraceLine(Interlocked.Increment(ref _seq), DateTime.Now.ToString("HH:mm:ss.fff"), dir, label, hex));
            if (_trace.Count > 500) _trace.RemoveAt(0);
        }
        Raise();
    }

    private void AddInfo(string text) => Add("--", text, "");
    private void Raise() => OnChange?.Invoke();

    private static HsmsOptions Opt(ConnectionMode mode, int port) => new()
    {
        Mode = mode, Host = "127.0.0.1", Port = port,
        T3Seconds = 5, T5Seconds = 1, T6Seconds = 2, T7Seconds = 3, LinktestIntervalSeconds = 30
    };

    private static EquipmentModel DemoModel()
    {
        var m = new EquipmentModel { Mdln = "DEMO-EQP", SoftRev = "1.0.0" };
        m.StatusVariables[1] = new StatusVariable { Id = 1, Name = "ProcessState", Value = SecsItem.A("IDLE") };
        m.StatusVariables[2] = new StatusVariable { Id = 2, Name = "Temperature", Units = "C", Value = SecsItem.F4(25.5f) };
        m.DataVariables[10] = new DataVariable { Id = 10, Name = "WaferId", Value = SecsItem.A("W777") };
        m.EquipmentConstants[1] = new EquipmentConstant
        {
            Id = 1, Name = "MaxTemp", Units = "C",
            Min = SecsItem.U2(0), Max = SecsItem.U2(300), Default = SecsItem.U2(200), Value = SecsItem.U2(200)
        };
        // 預先定義報表 + 連結事件，讓「觸發事件」可即時運作
        m.DefineReport(1, new uint[] { 10, 1 });
        var ce = new CollectionEvent { Id = 101, Name = "ProcessStart" };
        ce.LinkedReportIds.Add(1);
        m.CollectionEvents[101] = ce;
        m.Alarms[5] = new AlarmDefinition { Id = 5, Code = 1, Text = "Temperature too high", Enabled = true };
        return m;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            _host?.Disconnect();
            _eqp?.Disconnect();
            await Task.Delay(80);
            if (_host != null) await _host.DisposeAsync();
            if (_eqp != null) await _eqp.DisposeAsync();
        }
        catch { /* best effort */ }
    }
}
