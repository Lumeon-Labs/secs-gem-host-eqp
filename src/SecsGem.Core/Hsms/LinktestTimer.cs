namespace SecsGem.Core.Hsms;

/// <summary>
/// 以 PeriodicTimer 週期性觸發 Linktest。生命週期：進入 SELECTED 時 Start()、離開時 Stop()。
/// </summary>
public sealed class LinktestTimer : IDisposable
{
    private readonly Action _onFire;
    private PeriodicTimer? _timer;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public LinktestTimer(Action onFire) => _onFire = onFire;

    public void Start(TimeSpan interval)
    {
        Stop();
        _cts = new CancellationTokenSource();
        _timer = new PeriodicTimer(interval);
        _ = RunAsync(_timer, _cts.Token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _timer?.Dispose();
        _cts = null;
        _timer = null;
    }

    private async Task RunAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                _onFire();
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
