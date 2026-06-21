using System.Collections.Concurrent;
using System.Diagnostics;
using SecsGem.Core.Gem;
using SecsGem.Core.Hsms;
using SecsGem.Core.Messages;
using SecsGem.Core.Secs2;
using SecsGem.Core.Session;

namespace SecsGem.Scenarios;

public sealed class StepResult
{
    public int Index { get; set; }
    public string Op { get; set; } = "";
    public string? Desc { get; set; }
    public bool Ok { get; set; }
    public string Detail { get; set; } = "";
}

public sealed class ScenarioResult
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public List<StepResult> Steps { get; } = new();
    public List<string> Trace { get; } = new();
    public long ElapsedMs { get; set; }
}

/// <summary>
/// 場景執行器：以真實 TCP loopback 拉起 EQP(passive)+Host(active)，依序執行步驟並斷言。
/// </summary>
public sealed class ScenarioRunner
{
    private const int StepReplyTimeoutMs = 4000;

    public async Task<ScenarioResult> RunAsync(ScenarioFile scenario, int port)
    {
        var result = new ScenarioResult { Name = scenario.Name, Description = scenario.Description };
        var sw = Stopwatch.StartNew();

        var model = scenario.Equipment.BuildModel();
        var eqp = new SecsSession(Options(ConnectionMode.Passive, port), SecsRole.Equipment);
        var host = new SecsSession(Options(ConnectionMode.Active, port), SecsRole.Host);
        var eqHandler = new GemEquipmentHandler(eqp, model);
        var hostHandler = new GemHostHandler(host);

        var events = new ConcurrentQueue<(uint ceid, SecsItem reports)>();
        var alarms = new ConcurrentQueue<(uint alid, bool set, string txt)>();
        hostHandler.EventReportReceived += (c, r) => events.Enqueue((c, r));
        hostHandler.AlarmReceived += (a, s, t) => alarms.Enqueue((a, s, t));
        host.MessageLogged += (m, outbound) => result.Trace.Add($"{(outbound ? "H→E" : "E→H")}  {m.Label}");

        try
        {
            eqp.Connect();
            await Task.Delay(150);
            host.Connect();
            var connected = await WaitAsync(() => host.State == HsmsState.Selected && eqp.State == HsmsState.Selected, 8000);
            if (!connected)
            {
                result.Error = $"連線失敗：eqp={eqp.State} host={host.State}";
                return Finish(result, sw);
            }

            var i = 0;
            foreach (var step in scenario.Steps)
            {
                var sr = new StepResult { Index = i++, Op = step.Op, Desc = step.Desc };
                try
                {
                    await ExecuteStepAsync(step, host, eqHandler, events, alarms, sr);
                }
                catch (Exception ex)
                {
                    sr.Ok = false;
                    sr.Detail = $"例外：{ex.Message}";
                }
                result.Steps.Add(sr);
            }

            result.Ok = result.Steps.All(s => s.Ok);
        }
        catch (Exception ex)
        {
            result.Error = ex.Message;
        }
        finally
        {
            host.Disconnect();
            eqp.Disconnect();
            await Task.Delay(100);
            await host.DisposeAsync();
            await eqp.DisposeAsync();
        }
        return Finish(result, sw);
    }

    private static ScenarioResult Finish(ScenarioResult r, Stopwatch sw)
    {
        sw.Stop();
        r.ElapsedMs = sw.ElapsedMilliseconds;
        if (r.Error != null) r.Ok = false;
        return r;
    }

    private async Task ExecuteStepAsync(
        StepDef step, SecsSession host, GemEquipmentHandler eq,
        ConcurrentQueue<(uint ceid, SecsItem reports)> events,
        ConcurrentQueue<(uint alid, bool set, string txt)> alarms,
        StepResult sr)
    {
        switch (step.Op.ToLowerInvariant())
        {
            case "send":
            {
                var (s, f) = ParseSxf(step.Sxf!);
                var body = SmlJson.ToItemOrNull(step.Body);
                var msg = new SecsMessage(s, f, step.Wbit, body);
                if (!string.IsNullOrEmpty(step.Expect))
                {
                    var reply = await host.SendAndWaitAsync(msg, Cts());
                    if (reply.Sxfy != step.Expect)
                    {
                        sr.Ok = false; sr.Detail = $"期待 {step.Expect}，實際 {reply.Sxfy}"; return;
                    }
                    sr.Detail = $"{step.Sxf} → {reply.Sxfy}";
                    RunAsserts(step.Asserts, reply.Root, sr);
                    if (sr.Detail.StartsWith("ASSERT")) return;
                    sr.Ok = true;
                }
                else
                {
                    await host.SendAsync(msg);
                    sr.Ok = true; sr.Detail = $"已送 {step.Sxf}";
                }
                break;
            }
            case "trigger-event":
            {
                var reply = await eq.TriggerEventAsync(step.Ceid);
                sr.Ok = reply != null;
                sr.Detail = reply != null ? $"CEID {step.Ceid} → S6F11 → {reply!.Sxfy}" : $"CEID {step.Ceid} 觸發失敗（未啟用或未通訊）";
                break;
            }
            case "set-alarm":
            {
                var reply = await eq.SendAlarmAsync(step.Alid, step.Set);
                sr.Ok = reply != null;
                sr.Detail = reply != null ? $"ALID {step.Alid} set={step.Set} → S5F1 → {reply!.Sxfy}" : $"ALID {step.Alid} 未啟用";
                break;
            }
            case "expect-event":
            {
                var found = await PollQueueAsync(events, e => e.ceid == step.Ceid, StepReplyTimeoutMs);
                if (found is null) { sr.Ok = false; sr.Detail = $"未收到 CEID {step.Ceid} 事件報表"; return; }
                sr.Detail = $"收到 CEID {step.Ceid} 事件報表";
                RunAsserts(step.Asserts, found.Value.reports, sr);
                sr.Ok = !sr.Detail.StartsWith("ASSERT");
                break;
            }
            case "expect-alarm":
            {
                var found = await PollQueueAsync(alarms, a => a.alid == step.Alid, StepReplyTimeoutMs);
                sr.Ok = found != null;
                sr.Detail = found != null ? $"收到 ALID {step.Alid} 警報（set={found.Value.set}）" : $"未收到 ALID {step.Alid} 警報";
                break;
            }
            case "delay":
                await Task.Delay(step.DelayMs);
                sr.Ok = true; sr.Detail = $"延遲 {step.DelayMs}ms";
                break;
            default:
                sr.Ok = false; sr.Detail = $"未知 Op：{step.Op}";
                break;
        }
    }

    private static void RunAsserts(List<AssertDef>? asserts, SecsItem? root, StepResult sr)
    {
        if (asserts is null || asserts.Count == 0) { sr.Ok = true; return; }
        if (root is null) { sr.Ok = false; sr.Detail = "ASSERT：body 為空"; return; }

        foreach (var a in asserts)
        {
            var node = Navigate(root, a.Path);
            if (node is null) { sr.Ok = false; sr.Detail = $"ASSERT 路徑 {a.Path} 不存在"; return; }
            if (a.Ascii != null && node.GetAscii() != a.Ascii) { sr.Ok = false; sr.Detail = $"ASSERT {a.Path} ascii 期待 \"{a.Ascii}\" 實際 \"{node.GetAscii()}\""; return; }
            if (a.U4 != null && ToU4(node) != (uint)a.U4) { sr.Ok = false; sr.Detail = $"ASSERT {a.Path} U4 期待 {a.U4} 實際 {ToU4(node)}"; return; }
            if (a.Bin != null && (node.GetBinary().Length == 0 || node.GetBinary()[0] != a.Bin)) { sr.Ok = false; sr.Detail = $"ASSERT {a.Path} bin[0] 期待 {a.Bin}"; return; }
        }
        sr.Ok = true;
        sr.Detail += $"（{asserts.Count} 斷言通過）";
    }

    private static SecsItem? Navigate(SecsItem root, string path)
    {
        if (string.IsNullOrEmpty(path)) return root;
        var cur = root;
        foreach (var p in path.Split('.'))
        {
            if (!int.TryParse(p, out var idx) || cur.Format != SecsFormat.L || idx >= cur.Count) return null;
            cur = cur[idx];
        }
        return cur;
    }

    private static async Task<T?> PollQueueAsync<T>(ConcurrentQueue<T> q, Func<T, bool> match, int timeoutMs) where T : struct
    {
        var sw = Stopwatch.StartNew();
        var snapshot = new List<T>();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            while (q.TryDequeue(out var item)) snapshot.Add(item);
            foreach (var s in snapshot) if (match(s)) return s;
            await Task.Delay(20);
        }
        return null;
    }

    private static (byte s, byte f) ParseSxf(string sxf)
    {
        var t = sxf.ToUpperInvariant().TrimStart('S');
        var idx = t.IndexOf('F');
        return ((byte)int.Parse(t[..idx]), (byte)int.Parse(t[(idx + 1)..]));
    }

    private static uint ToU4(SecsItem it) => it.Format switch
    {
        SecsFormat.U1 => it.GetU1(),
        SecsFormat.U2 => it.GetU2(),
        SecsFormat.U4 => it.GetU4(),
        SecsFormat.U8 => (uint)it.GetU8(),
        SecsFormat.I1 => (uint)it.GetI1(),
        SecsFormat.I2 => (uint)it.GetI2(),
        SecsFormat.I4 => (uint)it.GetI4(),
        SecsFormat.I8 => (uint)it.GetI8(),
        SecsFormat.A => uint.TryParse(it.GetAscii(), out var v) ? v : 0u,
        _ => 0u
    };

    private static CancellationToken Cts() => new CancellationTokenSource(StepReplyTimeoutMs).Token;

    private static HsmsOptions Options(ConnectionMode mode, int port) => new()
    {
        Mode = mode, Host = "127.0.0.1", Port = port,
        T3Seconds = 5, T5Seconds = 1, T6Seconds = 2, T7Seconds = 3, LinktestIntervalSeconds = 30
    };

    private static async Task<bool> WaitAsync(Func<bool> cond, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (cond()) return true;
            await Task.Delay(20);
        }
        return cond();
    }
}
