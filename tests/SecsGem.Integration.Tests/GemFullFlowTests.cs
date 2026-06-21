using SecsGem.Core.Gem;
using SecsGem.Core.Hsms;
using SecsGem.Core.Messages;
using SecsGem.Core.Secs2;
using Xunit;

namespace SecsGem.Integration.Tests;

/// <summary>
/// 完整 GEM 流程 loopback：報表定義鏈→事件報表、EC 讀寫、host command、警報、S9F7。
/// </summary>
public class GemFullFlowTests
{
    private static EquipmentModel BuildModel()
    {
        var m = new EquipmentModel { Mdln = "EQP-X", SoftRev = "2.3.4" };
        m.StatusVariables[1] = new StatusVariable { Id = 1, Name = "ProcessState", Value = SecsItem.A("RUN") };
        m.DataVariables[10] = new DataVariable { Id = 10, Name = "WaferId", Value = SecsItem.A("W123") };
        m.EquipmentConstants[1] = new EquipmentConstant
        {
            Id = 1, Name = "MaxTemp", Units = "C",
            Min = SecsItem.U2(0), Max = SecsItem.U2(300), Default = SecsItem.U2(200), Value = SecsItem.U2(200)
        };
        m.CollectionEvents[101] = new CollectionEvent { Id = 101, Name = "ProcessStart" };
        m.Alarms[5] = new AlarmDefinition { Id = 5, Code = 1, Text = "Temp high", Enabled = true };
        return m;
    }

    [Fact]
    public async Task Report_link_enable_trigger_delivers_event_to_host()
    {
        var model = BuildModel();
        GemEquipmentHandler? eq = null;
        await TestSupport.WithPairAsync(
            wireEqp: e => eq = new GemEquipmentHandler(e, model),
            body: async (eqp, host) =>
            {
                var hostH = new GemHostHandler(host);
                var evt = new TaskCompletionSource<(uint ceid, SecsItem reports)>(TaskCreationOptions.RunContinuationsAsynchronously);
                hostH.EventReportReceived += (ceid, reports) => evt.TrySetResult((ceid, reports));

                await host.SendAndWaitAsync(new SecsMessage(1, 13, true, SecsItem.L()));

                // S2F33 Define Report: RPTID 1 → [DVID 10, SVID 1]
                await host.SendAndWaitAsync(new SecsMessage(2, 33, true, SecsItem.L(
                    SecsItem.U4(0),
                    SecsItem.L(SecsItem.L(SecsItem.U4(1), SecsItem.L(SecsItem.U4(10), SecsItem.U4(1)))))));

                // S2F35 Link Event: CEID 101 → RPTID 1
                var lr = await host.SendAndWaitAsync(new SecsMessage(2, 35, true, SecsItem.L(
                    SecsItem.U4(0),
                    SecsItem.L(SecsItem.L(SecsItem.U4(101), SecsItem.L(SecsItem.U4(1)))))));
                Assert.Equal(0x00, lr.Root!.GetBinary()[0]); // LRACK

                // S2F37 Enable Event 101
                await host.SendAndWaitAsync(new SecsMessage(2, 37, true,
                    SecsItem.L(SecsItem.Boolean(true), SecsItem.L(SecsItem.U4(101)))));

                // EQP triggers event → S6F11 → host S6F12
                var s6f12 = await eq!.TriggerEventAsync(101);
                Assert.NotNull(s6f12);
                Assert.Equal("S6F12", s6f12!.Sxfy);

                var winner = await Task.WhenAny(evt.Task, Task.Delay(3000));
                Assert.True(winner == evt.Task, "host 未收到事件報表");
                var (ceid, reports) = evt.Task.Result;
                Assert.Equal(101u, ceid);
                Assert.Equal(1, reports.Count);              // 一份報表
                Assert.Equal(1u, reports[0][0].GetU4());     // RPTID = 1
                var vals = reports[0][1];
                Assert.Equal("W123", vals[0].GetAscii());    // DVID 10
                Assert.Equal("RUN", vals[1].GetAscii());     // SVID 1
            });
    }

    [Fact]
    public async Task EquipmentConstant_set_and_read_back()
    {
        var model = BuildModel();
        await TestSupport.WithPairAsync(
            wireEqp: e => _ = new GemEquipmentHandler(e, model),
            body: async (eqp, host) =>
            {
                // S2F15 set EC 1 = 250
                var eac = await host.SendAndWaitAsync(new SecsMessage(2, 15, true,
                    SecsItem.L(SecsItem.L(SecsItem.U4(1), SecsItem.U2(250)))));
                Assert.Equal(0x00, eac.Root!.GetBinary()[0]); // EAC

                // S2F13 read EC 1
                var ecv = await host.SendAndWaitAsync(new SecsMessage(2, 13, true, SecsItem.L(SecsItem.U4(1))));
                Assert.Equal((ushort)250, ecv.Root![0].GetU2());

                // S2F41 Host Command START
                var hc = await host.SendAndWaitAsync(new SecsMessage(2, 41, true,
                    SecsItem.L(SecsItem.A("START"), SecsItem.L())));
                Assert.Equal("S2F42", hc.Sxfy);
                Assert.Equal(0x00, hc.Root![0].GetBinary()[0]); // HCACK
            });
    }

    [Fact]
    public async Task Alarm_set_reported_to_host()
    {
        var model = BuildModel();
        GemEquipmentHandler? eq = null;
        await TestSupport.WithPairAsync(
            wireEqp: e => eq = new GemEquipmentHandler(e, model),
            body: async (eqp, host) =>
            {
                var hostH = new GemHostHandler(host);
                var alarm = new TaskCompletionSource<(uint id, bool set, string txt)>(TaskCreationOptions.RunContinuationsAsynchronously);
                hostH.AlarmReceived += (id, set, txt) => alarm.TrySetResult((id, set, txt));

                var s5f2 = await eq!.SendAlarmAsync(5, true);
                Assert.NotNull(s5f2);
                Assert.Equal("S5F2", s5f2!.Sxfy);

                var winner = await Task.WhenAny(alarm.Task, Task.Delay(3000));
                Assert.True(winner == alarm.Task, "host 未收到警報");
                Assert.Equal(5u, alarm.Task.Result.id);
                Assert.True(alarm.Task.Result.set);
                Assert.Equal("Temp high", alarm.Task.Result.txt);
            });
    }

    [Fact]
    public async Task Malformed_body_triggers_S9F7()
    {
        var model = BuildModel();
        await TestSupport.WithPairAsync(
            wireEqp: e => _ = new GemEquipmentHandler(e, model),
            body: async (eqp, host) =>
            {
                var s9 = new TaskCompletionSource<SecsMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
                host.PrimaryReceived += m => { if (m is { Stream: 9, Function: 7 }) s9.TrySetResult(m); };

                // 直接送一個 body 含未知 format code 的 S1F5 frame → EQP 解碼失敗 → S9F7
                var bad = HsmsMessageBuilder.BuildDataFrame(0, stream: 1, function: 5, wbit: true,
                    systemBytes: 12345, body: new byte[] { 0xFD, 0x01, 0x00 });
                await host.Connection.SendDataAsync(bad);

                var winner = await Task.WhenAny(s9.Task, Task.Delay(3000));
                Assert.True(winner == s9.Task, "未收到 S9F7");
                Assert.Equal(7, s9.Task.Result.Function);
            });
    }
}
