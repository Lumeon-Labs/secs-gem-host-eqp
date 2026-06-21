using SecsGem.Core.Hsms;
using Xunit;

namespace SecsGem.Integration.Tests;

/// <summary>
/// HSMS 控制平面 loopback 測試：EQP(passive) + Host(active) 經真實 127.0.0.1 TCP 連線。
/// </summary>
public class HsmsLoopbackTests
{
    private static HsmsOptions Opt(ConnectionMode mode, int port) => new()
    {
        Mode = mode,
        Host = "127.0.0.1",
        Port = port,
        T5Seconds = 1,        // 縮短重連等待，加速測試
        LinktestIntervalSeconds = 1
    };

    [Fact]
    public async Task Select_handshake_drives_both_sides_to_Selected()
    {
        var port = TestSupport.GetFreePort();
        await using var eqp = new HsmsConnection(Opt(ConnectionMode.Passive, port));
        await using var host = new HsmsConnection(Opt(ConnectionMode.Active, port));

        eqp.Connect();
        await Task.Delay(150);   // 確保 listener 起來
        host.Connect();

        var ok = await TestSupport.WaitForAsync(
            () => eqp.State == HsmsState.Selected && host.State == HsmsState.Selected, 5000);

        Assert.True(ok, $"未進入 SELECTED：eqp={eqp.State} host={host.State}");
    }

    [Fact]
    public async Task Linktest_keeps_session_alive_after_select()
    {
        var port = TestSupport.GetFreePort();
        await using var eqp = new HsmsConnection(Opt(ConnectionMode.Passive, port));
        await using var host = new HsmsConnection(Opt(ConnectionMode.Active, port));

        eqp.Connect();
        await Task.Delay(150);
        host.Connect();

        await TestSupport.WaitForAsync(
            () => eqp.State == HsmsState.Selected && host.State == HsmsState.Selected, 5000);

        // 等待數個 Linktest 週期（interval=1s），確認連線維持 SELECTED 不掉線
        await Task.Delay(2500);
        Assert.Equal(HsmsState.Selected, host.State);
        Assert.Equal(HsmsState.Selected, eqp.State);
    }

    [Fact]
    public async Task Host_disconnect_returns_host_to_NotConnected()
    {
        var port = TestSupport.GetFreePort();
        await using var eqp = new HsmsConnection(Opt(ConnectionMode.Passive, port));
        await using var host = new HsmsConnection(Opt(ConnectionMode.Active, port));

        eqp.Connect();
        await Task.Delay(150);
        host.Connect();
        await TestSupport.WaitForAsync(
            () => host.State == HsmsState.Selected && eqp.State == HsmsState.Selected, 5000);

        host.Disconnect();

        var down = await TestSupport.WaitForAsync(() => host.State == HsmsState.NotConnected, 5000);
        Assert.True(down, $"Host 未回到 NotConnected：host={host.State}");
    }
}
