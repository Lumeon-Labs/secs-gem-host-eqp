using SecsGem.Core.Hsms;
using SecsGem.Core.Messages;
using SecsGem.Core.Secs2;
using SecsGem.Core.Session;
using Xunit;

namespace SecsGem.Integration.Tests;

/// <summary>
/// SECS-II 資料平面 loopback 測試：經真實 TCP 完成 SxFy primary/secondary 交易。
/// </summary>
public class SecsSessionTests
{
    [Fact]
    public async Task S1F1_AreYouThere_returns_S1F2_OnlineData()
    {
        await TestSupport.WithPairAsync(
            wireEqp: e => e.PrimaryReceived += m =>
            {
                if (m is { Stream: 1, Function: 1 })
                    _ = e.ReplyAsync(m, 2, SecsItem.L(SecsItem.A("MDLN-01"), SecsItem.A("1.0.0")));
            },
            body: async (eqp, host) =>
            {
                var reply = await host.SendAndWaitAsync(new SecsMessage(1, 1, replyExpected: true));
                Assert.Equal(1, reply.Stream);
                Assert.Equal(2, reply.Function);
                Assert.NotNull(reply.Root);
                Assert.Equal(2, reply.Root!.Count);
                Assert.Equal("MDLN-01", reply.Root[0].GetAscii());
                Assert.Equal("1.0.0", reply.Root[1].GetAscii());
            });
    }

    [Fact]
    public async Task SendAndWait_times_out_when_no_reply_T3()
    {
        await TestSupport.WithPairAsync(
            wireEqp: null,   // EQP 不回覆 → 觸發 T3（測試設定 T3=3s）
            body: async (eqp, host) =>
            {
                await Assert.ThrowsAsync<TimeoutException>(
                    () => host.SendAndWaitAsync(new SecsMessage(1, 1, replyExpected: true)));
            });
    }

    [Fact]
    public async Task Pending_transaction_fails_fast_on_disconnect()
    {
        // 交易進行中斷線，SendAndWaitAsync 應立即失敗，而非苦等到 T3（測試 T3=3s）。
        await TestSupport.WithPairAsync(
            wireEqp: null,   // EQP 不回覆
            body: async (eqp, host) =>
            {
                var task = host.SendAndWaitAsync(new SecsMessage(1, 1, replyExpected: true));
                await Task.Delay(200);
                host.Disconnect();

                var done = await Task.WhenAny(task, Task.Delay(2500));
                Assert.True(done == task, "pending 交易應在斷線後快速結束，而非等到 T3");
                await Assert.ThrowsAnyAsync<Exception>(() => task);
            });
    }

    [Fact]
    public async Task Idle_connection_survives_past_T8()
    {
        // 連線閒置超過 T8（5s）且無 Linktest（測試設定 30s）時仍須維持 SELECTED：
        // T8 字元間隔逾時不可套用在「等待下一個訊息」的閒置期。
        await TestSupport.WithPairAsync(
            wireEqp: null,
            body: async (eqp, host) =>
            {
                await Task.Delay(6000);
                Assert.Equal(HsmsState.Selected, host.State);
                Assert.Equal(HsmsState.Selected, eqp.State);
            });
    }

    [Fact]
    public async Task Body_with_nested_list_survives_round_trip()
    {
        await TestSupport.WithPairAsync(
            wireEqp: e => e.PrimaryReceived += m =>
            {
                if (m is { Stream: 2, Function: 41 })
                    _ = e.ReplyAsync(m, 42, SecsItem.L(SecsItem.B(0x00), m.Root![1]));
            },
            body: async (eqp, host) =>
            {
                var cmd = new SecsMessage(2, 41, replyExpected: true, root: SecsItem.L(
                    SecsItem.A("START"),
                    SecsItem.L(SecsItem.L(SecsItem.A("PPID"), SecsItem.A("RECIPE-7")))));

                var reply = await host.SendAndWaitAsync(cmd);

                Assert.Equal("S2F42", reply.Sxfy);
                Assert.Equal(0x00, reply.Root![0].GetBinary()[0]);
                Assert.Equal("PPID", reply.Root[1][0][0].GetAscii());
                Assert.Equal("RECIPE-7", reply.Root[1][0][1].GetAscii());
            });
    }
}
