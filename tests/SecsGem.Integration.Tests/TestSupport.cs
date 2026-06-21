using System.Diagnostics;
using System.Runtime.CompilerServices;
using SecsGem.Core.Hsms;
using SecsGem.Core.Session;
using Xunit.Sdk;

namespace SecsGem.Integration.Tests;

internal static class TestSupport
{
    // 整合測試大量使用 async loopback；預設 threadpool 緩慢擴張會在組合執行時餓死
    // 事件迴圈/接收迴圈的 continuation，導致 Select 握手逾時。提高最小執行緒數消除此 starvation。
    [ModuleInitializer]
    internal static void InitThreadPool() => ThreadPool.SetMinThreads(64, 64);

    /// <summary>建立測試用 HSMS 設定（縮短逾時加速測試；Linktest 間隔放大避免短測試期間 churn）。</summary>
    public static HsmsOptions Options(ConnectionMode mode, int port) => new()
    {
        Mode = mode,
        Host = "127.0.0.1",
        Port = port,
        T3Seconds = 3,
        T5Seconds = 1,
        T6Seconds = 2,
        T7Seconds = 3,
        LinktestIntervalSeconds = 30
    };

    /// <summary>
    /// 建立 EQP(passive)+Host(active) 配對，連到 SELECTED 後執行 body，最後保證乾淨拆除
    /// （先 Disconnect 停止 passive relisten，再 await DisposeAsync 釋放資源，避免跨測試殘留）。
    /// </summary>
    public static async Task WithPairAsync(
        Action<SecsSession>? wireEqp,
        Func<SecsSession, SecsSession, Task> body)
    {
        var port = GetFreePort();
        var eqp = new SecsSession(Options(ConnectionMode.Passive, port), SecsRole.Equipment);
        var host = new SecsSession(Options(ConnectionMode.Active, port), SecsRole.Host);
        wireEqp?.Invoke(eqp);
        try
        {
            eqp.Connect();
            await Task.Delay(150);
            host.Connect();
            var ok = await WaitForAsync(
                () => host.State == HsmsState.Selected && eqp.State == HsmsState.Selected, 8000);
            if (!ok)
                throw new XunitException($"連線未進入 SELECTED：eqp={eqp.State} host={host.State}");
            await body(eqp, host);
        }
        finally
        {
            host.Disconnect();
            eqp.Disconnect();
            await Task.Delay(100);
            await host.DisposeAsync();
            await eqp.DisposeAsync();
        }
    }

    // 單調遞增的測試 port 配置器：避免同一執行回合中多個整合測試重用 OS ephemeral port
    // 造成的競爭/殘留 listener 衝突（真實 TCP loopback 測試需要嚴格的 port 隔離）。
    private static int _nextPort = 26000;

    /// <summary>配置一個本回合唯一的 loopback TCP port。</summary>
    public static int GetFreePort() => Interlocked.Increment(ref _nextPort);

    /// <summary>輪詢條件直到成立或逾時。</summary>
    public static async Task<bool> WaitForAsync(Func<bool> condition, int timeoutMs = 5000, int pollMs = 20)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (condition()) return true;
            await Task.Delay(pollMs);
        }
        return condition();
    }
}
