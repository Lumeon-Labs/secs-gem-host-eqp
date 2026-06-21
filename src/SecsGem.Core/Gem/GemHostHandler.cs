using SecsGem.Core.Messages;
using SecsGem.Core.Secs2;
using SecsGem.Core.Session;

namespace SecsGem.Core.Gem;

/// <summary>
/// GEM 主機端行為（SEMI E30）。自動回應設備主動送來的訊息（事件報表 / 警報 / 終端），
/// 並以事件對外揭露內容，供 UI / 場景斷言使用。
/// </summary>
public sealed class GemHostHandler
{
    private readonly SecsSession _session;

    /// <summary>收到事件報表 S6F11（CEID, reports 根項目）。</summary>
    public event Action<uint, SecsItem>? EventReportReceived;
    /// <summary>收到警報 S5F1（ALID, set, ALTX）。</summary>
    public event Action<uint, bool, string>? AlarmReceived;
    /// <summary>收到終端訊息 S10F1（TID, TEXT）。</summary>
    public event Action<uint, string>? TerminalReceived;
    /// <summary>收到 S9 錯誤訊息。</summary>
    public event Action<SecsMessage>? ErrorReceived;

    public GemHostHandler(SecsSession session)
    {
        _session = session;
        _session.PrimaryReceived += OnPrimary;
    }

    private void OnPrimary(SecsMessage m) => _ = HandleAsync(m);

    private async Task HandleAsync(SecsMessage m)
    {
        try
        {
            switch ((m.Stream, m.Function))
            {
                case (6, 11): await S6F11(m); break;
                case (5, 1): await S5F1(m); break;
                case (10, 1): await S10F1(m); break;
                case (9, _): ErrorReceived?.Invoke(m); break;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"GEM host handler error {m.Sxfy}: {ex.Message}");
        }
    }

    // S6F11 Event Report → S6F12 ACKC6
    private Task S6F11(SecsMessage m)
    {
        if (m.Root is { Count: >= 3 })
        {
            var ceid = GemEquipmentHandler.ToU4(m.Root[1]);
            EventReportReceived?.Invoke(ceid, m.Root[2]);
        }
        return _session.ReplyAsync(m, 12, SecsItem.B(0x00)); // ACKC6
    }

    // S5F1 Alarm Report → S5F2 ACKC5
    private Task S5F1(SecsMessage m)
    {
        if (m.Root is { Count: >= 3 })
        {
            var alcd = m.Root[0].GetBinary()[0];
            var set = (alcd & 0x80) != 0;
            var alid = GemEquipmentHandler.ToU4(m.Root[1]);
            var altx = m.Root[2].GetAscii();
            AlarmReceived?.Invoke(alid, set, altx);
        }
        return _session.ReplyAsync(m, 2, SecsItem.B(0x00)); // ACKC5
    }

    // S10F1 Terminal Request → S10F2 ACKC10
    private Task S10F1(SecsMessage m)
    {
        if (m.Root is { Count: >= 2 })
            TerminalReceived?.Invoke(GemEquipmentHandler.ToU4(m.Root[0]), m.Root[1].GetAscii());
        return _session.ReplyAsync(m, 2, SecsItem.B(0x00)); // ACKC10
    }
}
