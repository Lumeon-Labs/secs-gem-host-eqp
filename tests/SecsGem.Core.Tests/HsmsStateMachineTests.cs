using SecsGem.Core.Hsms;
using Xunit;

namespace SecsGem.Core.Tests;

public class HsmsStateMachineTests
{
    private static HsmsConnectionStateMachine Make(List<byte[]> sent) => new(
        new HsmsOptions { Mode = ConnectionMode.Active },
        sendBytes: b => { sent.Add(b); return Task.CompletedTask; },
        startTimer: _ => { },
        cancelTimer: _ => { },
        log: _ => { },
        notifyStateChanged: (_, _) => { },
        deliverData: _ => Task.CompletedTask);

    [Fact]
    public async Task Reject_req_does_not_send_a_reply()
    {
        // 收到 Reject.req（SType=7）不可回送另一個 Reject.req，否則與會拒絕的對端形成 Reject 迴圈。
        var sent = new List<byte[]>();
        var sm = Make(sent);

        var reject = new HsmsMessage { SType = 7, HeaderByte2 = 1, HeaderByte3 = 4, SystemBytes = 9 };
        await sm.ProcessAsync(new MessageReceivedEvent(reject));

        Assert.Empty(sent);
    }

    [Fact]
    public async Task Unknown_control_stype_is_rejected_once()
    {
        // 未知控制 SType（非 0-9 已知者）→ 回送一個 Reject.req（reason=1）。
        var sent = new List<byte[]>();
        var sm = Make(sent);

        var weird = new HsmsMessage { SType = 99, SystemBytes = 3 };
        await sm.ProcessAsync(new MessageReceivedEvent(weird));

        Assert.Single(sent);
        Assert.Equal(7, sent[0][9]); // 送出的 frame SType 欄位 = 7 (Reject.req)
    }
}
