using SecsGem.Core.Gem;
using SecsGem.Core.Messages;
using SecsGem.Core.Secs2;
using SecsGem.Core.Session;
using Xunit;

namespace SecsGem.Integration.Tests;

/// <summary>
/// GEM 設備端行為 loopback 測試：Host 驅動，EQP 由 GemEquipmentHandler 自動回應。
/// </summary>
public class GemEquipmentTests
{
    private static EquipmentModel BuildModel()
    {
        var m = new EquipmentModel { Mdln = "EQP-X", SoftRev = "2.3.4" };
        m.StatusVariables[1] = new StatusVariable { Id = 1, Name = "ProcessState", Units = "", Value = SecsItem.A("IDLE") };
        m.StatusVariables[2] = new StatusVariable { Id = 2, Name = "Temperature", Units = "C", Value = SecsItem.F4(25.5f) };
        return m;
    }

    [Fact]
    public async Task Full_S1_flow_establish_status_namelist_control()
    {
        var model = BuildModel();
        await TestSupport.WithPairAsync(
            wireEqp: e => _ = new GemEquipmentHandler(e, model),
            body: async (eqp, host) =>
            {
                // S1F13 Establish Communications
                var r14 = await host.SendAndWaitAsync(new SecsMessage(1, 13, true, SecsItem.L()));
                Assert.Equal("S1F14", r14.Sxfy);
                Assert.Equal(0x00, r14.Root![0].GetBinary()[0]);
                Assert.Equal(GemCommunicationState.Communicating, model.CommunicationState);

                // S1F1 Are You There
                var r2 = await host.SendAndWaitAsync(new SecsMessage(1, 1, true));
                Assert.Equal("EQP-X", r2.Root![0].GetAscii());
                Assert.Equal("2.3.4", r2.Root[1].GetAscii());

                // S1F3 Selected Equipment Status (SVID 1,2)
                var r4 = await host.SendAndWaitAsync(new SecsMessage(1, 3, true,
                    SecsItem.L(SecsItem.U4(1), SecsItem.U4(2))));
                Assert.Equal(2, r4.Root!.Count);
                Assert.Equal("IDLE", r4.Root[0].GetAscii());
                Assert.Equal(25.5f, r4.Root[1].GetF4());

                // S1F11 Status Variable Namelist (SVID 1)
                var r12 = await host.SendAndWaitAsync(new SecsMessage(1, 11, true, SecsItem.L(SecsItem.U4(1))));
                Assert.Equal(1u, r12.Root![0][0].GetU4());
                Assert.Equal("ProcessState", r12.Root[0][1].GetAscii());

                // S1F17 Request ON-LINE
                var r18 = await host.SendAndWaitAsync(new SecsMessage(1, 17, true));
                Assert.Equal(0x00, r18.Root!.GetBinary()[0]);
                Assert.Equal(GemControlState.OnlineRemote, model.ControlState);

                // S1F15 Request OFF-LINE
                var r16 = await host.SendAndWaitAsync(new SecsMessage(1, 15, true));
                Assert.Equal(0x00, r16.Root!.GetBinary()[0]);
                Assert.Equal(GemControlState.Offline, model.ControlState);
            });
    }

    [Fact]
    public async Task Unknown_stream_triggers_S9F3()
    {
        var model = BuildModel();
        await TestSupport.WithPairAsync(
            wireEqp: e => _ = new GemEquipmentHandler(e, model),
            body: async (eqp, host) =>
            {
                var s9 = new TaskCompletionSource<SecsMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
                host.PrimaryReceived += m => { if (m.Stream == 9) s9.TrySetResult(m); };

                await host.SendAsync(new SecsMessage(99, 1, replyExpected: true));

                var winner = await Task.WhenAny(s9.Task, Task.Delay(3000));
                Assert.True(winner == s9.Task, "未收到 S9 回應");
                Assert.Equal(9, s9.Task.Result.Stream);
                Assert.Equal(3, s9.Task.Result.Function);
            });
    }

    [Fact]
    public async Task Unknown_function_in_supported_stream_triggers_S9F5()
    {
        var model = BuildModel();
        await TestSupport.WithPairAsync(
            wireEqp: e => _ = new GemEquipmentHandler(e, model),
            body: async (eqp, host) =>
            {
                var s9 = new TaskCompletionSource<SecsMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
                host.PrimaryReceived += m => { if (m.Stream == 9) s9.TrySetResult(m); };

                await host.SendAsync(new SecsMessage(1, 99, replyExpected: true));

                var winner = await Task.WhenAny(s9.Task, Task.Delay(3000));
                Assert.True(winner == s9.Task, "未收到 S9 回應");
                Assert.Equal(5, s9.Task.Result.Function);
            });
    }
}
