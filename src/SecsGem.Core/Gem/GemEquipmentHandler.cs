using SecsGem.Core.Messages;
using SecsGem.Core.Secs2;
using SecsGem.Core.Session;

namespace SecsGem.Core.Gem;

/// <summary>
/// GEM 設備端行為（SEMI E30）。掛在 SecsSession 上，自動回應 Host 請求，並提供 EQP→Host
/// 主動訊息（事件報表 S6F11、警報 S5F1、終端 S10F1）。涵蓋實務 GEM 全集 S1/S2/S5/S6/S9/S10。
/// </summary>
public sealed class GemEquipmentHandler
{
    private readonly SecsSession _session;
    private readonly EquipmentModel _model;
    private uint _dataId;

    private static readonly HashSet<int> SupportedStreams = new() { 1, 2, 5, 6, 9, 10 };

    public EquipmentModel Model => _model;

    public GemEquipmentHandler(SecsSession session, EquipmentModel model)
    {
        _session = session;
        _model = model;
        _session.PrimaryReceived += OnPrimary;
        _session.DecodeFailed += OnDecodeFailed;
    }

    private void OnPrimary(SecsMessage m) => _ = HandleAsync(m);

    private void OnDecodeFailed(byte[] header) =>
        _ = _session.SendAsync(new SecsMessage(9, 7, false, SecsItem.B(header))); // S9F7 Illegal Data

    private async Task HandleAsync(SecsMessage m)
    {
        try
        {
            switch ((m.Stream, m.Function))
            {
                // S1
                case (1, 1): await _session.ReplyAsync(m, 2, SecsItem.L(SecsItem.A(_model.Mdln), SecsItem.A(_model.SoftRev))); break;
                case (1, 13): await S1F13(m); break;
                case (1, 3): await S1F3(m); break;
                case (1, 11): await S1F11(m); break;
                case (1, 15): await S1F15(m); break;
                case (1, 17): await S1F17(m); break;
                // S2
                case (2, 13): await S2F13(m); break;
                case (2, 15): await S2F15(m); break;
                case (2, 29): await S2F29(m); break;
                case (2, 17): await _session.ReplyAsync(m, 18, SecsItem.A(Now())); break;
                case (2, 31): await _session.ReplyAsync(m, 32, SecsItem.B(0x00)); break;       // TIACK
                case (2, 33): await S2F33(m); break;
                case (2, 35): await S2F35(m); break;
                case (2, 37): await S2F37(m); break;
                case (2, 41): await S2F41(m); break;
                // S5
                case (5, 3): await S5F3(m); break;
                // S6
                case (6, 15): await S6F15(m); break;
                // S10
                case (10, 3): await _session.ReplyAsync(m, 4, SecsItem.B(0x00)); break;        // ACKC10
                // 收到的 S9 為錯誤通知（無回覆語意）→ 忽略，不可回送 S9F5
                case (9, _): break;
                default: await UnknownAsync(m); break;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"GEM handler error {m.Sxfy}: {ex.Message}");
        }
    }

    // ── S1 ──
    private Task S1F13(SecsMessage m)
    {
        _model.CommunicationState = GemCommunicationState.Communicating;
        return _session.ReplyAsync(m, 14, SecsItem.L(
            SecsItem.B(0x00),
            SecsItem.L(SecsItem.A(_model.Mdln), SecsItem.A(_model.SoftRev))));
    }

    private Task S1F3(SecsMessage m)
    {
        var values = SelectVars(NumericIdList(m.Root), _model.StatusVariables.Keys,
            id => _model.StatusVariables.TryGetValue(id, out var sv) ? sv.Value : SecsItem.L());
        return _session.ReplyAsync(m, 4, SecsItem.L(values));
    }

    private Task S1F11(SecsMessage m)
    {
        var rows = SelectVars(NumericIdList(m.Root), _model.StatusVariables.Keys, id =>
            _model.StatusVariables.TryGetValue(id, out var sv)
                ? SecsItem.L(SecsItem.U4(id), SecsItem.A(sv.Name), SecsItem.A(sv.Units))
                : SecsItem.L(SecsItem.U4(id), SecsItem.A(""), SecsItem.A("")));
        return _session.ReplyAsync(m, 12, SecsItem.L(rows));
    }

    private Task S1F15(SecsMessage m)
    {
        _model.ControlState = GemControlState.Offline;
        return _session.ReplyAsync(m, 16, SecsItem.B(0x00)); // OFLACK
    }

    private Task S1F17(SecsMessage m)
    {
        byte onlack = _model.ControlState == GemControlState.OnlineRemote ? (byte)0x02 : (byte)0x00;
        _model.ControlState = GemControlState.OnlineRemote;
        return _session.ReplyAsync(m, 18, SecsItem.B(onlack)); // ONLACK
    }

    // ── S2 ──
    private Task S2F13(SecsMessage m)
    {
        var values = SelectVars(NumericIdList(m.Root), _model.EquipmentConstants.Keys,
            id => _model.EquipmentConstants.TryGetValue(id, out var ec) ? ec.Value : SecsItem.L());
        return _session.ReplyAsync(m, 14, SecsItem.L(values));
    }

    private Task S2F15(SecsMessage m)
    {
        // body: L[ L[ECID, ECV] ... ]  → EAC 0
        if (m.Root is { Format: SecsFormat.L })
            foreach (var pair in m.Root.Items)
            {
                if (pair.Format != SecsFormat.L || pair.Count < 2) continue;
                var ecid = ToU4(pair[0]);
                if (_model.EquipmentConstants.TryGetValue(ecid, out var ec)) ec.Value = pair[1];
            }
        return _session.ReplyAsync(m, 16, SecsItem.B(0x00)); // EAC
    }

    private Task S2F29(SecsMessage m)
    {
        var rows = SelectVars(NumericIdList(m.Root), _model.EquipmentConstants.Keys, id =>
            _model.EquipmentConstants.TryGetValue(id, out var ec)
                ? SecsItem.L(SecsItem.U4(id), SecsItem.A(ec.Name), ec.Min, ec.Max, ec.Default, SecsItem.A(ec.Units))
                : SecsItem.L(SecsItem.U4(id), SecsItem.A(""), SecsItem.L(), SecsItem.L(), SecsItem.L(), SecsItem.A("")));
        return _session.ReplyAsync(m, 30, SecsItem.L(rows));
    }

    // S2F33 Define Report → S2F34 DRACK
    private Task S2F33(SecsMessage m)
    {
        // body: L[ DATAID, L[ L[RPTID, L[VID...]] ] ]
        var defs = m.Root is { Count: >= 2 } ? m.Root[1] : SecsItem.L();
        if (defs.Count == 0)
        {
            _model.DeleteAllReports();
        }
        else
        {
            foreach (var def in defs.Items)
            {
                if (def.Format != SecsFormat.L || def.Count < 2) continue;
                var rptid = ToU4(def[0]);
                var vids = NumericIdList(def[1]);
                if (vids.Count == 0) _model.Reports.TryRemove(rptid, out _);
                else _model.DefineReport(rptid, vids);
            }
        }
        return _session.ReplyAsync(m, 34, SecsItem.B(0x00)); // DRACK
    }

    // S2F35 Link Event Report → S2F36 LRACK
    private Task S2F35(SecsMessage m)
    {
        var links = m.Root is { Count: >= 2 } ? m.Root[1] : SecsItem.L();
        foreach (var link in links.Items)
        {
            if (link.Format != SecsFormat.L || link.Count < 2) continue;
            var ceid = ToU4(link[0]);
            _model.LinkEvent(ceid, NumericIdList(link[1]));
        }
        return _session.ReplyAsync(m, 36, SecsItem.B(0x00)); // LRACK
    }

    // S2F37 Enable/Disable Event Report → S2F38 ERACK
    private Task S2F37(SecsMessage m)
    {
        if (m.Root is { Count: >= 2 })
        {
            var enable = m.Root[0].Format == SecsFormat.Boolean ? m.Root[0].GetBoolean() : ToU4(m.Root[0]) != 0;
            var ceids = NumericIdList(m.Root[1]);
            if (ceids.Count == 0) _model.EnableAllEvents(enable);
            else foreach (var c in ceids) _model.EnableEvent(c, enable);
        }
        return _session.ReplyAsync(m, 38, SecsItem.B(0x00)); // ERACK
    }

    // S2F41 Host Command → S2F42 HCACK
    private Task S2F41(SecsMessage m)
    {
        var cpacks = new List<SecsItem>();
        if (m.Root is { Count: >= 2 } && m.Root[1].Format == SecsFormat.L)
            foreach (var cp in m.Root[1].Items)
                if (cp.Format == SecsFormat.L && cp.Count >= 1)
                    cpacks.Add(SecsItem.L(cp[0], SecsItem.B(0x00))); // CPNAME, CPACK=0
        return _session.ReplyAsync(m, 42, SecsItem.L(SecsItem.B(0x00), SecsItem.L(cpacks))); // HCACK=0
    }

    // ── S5 ──
    private Task S5F3(SecsMessage m)
    {
        // body: L[ ALED, ALID ]
        if (m.Root is { Count: >= 2 })
        {
            var enable = m.Root[0].Format == SecsFormat.Boolean ? m.Root[0].GetBoolean() : ToU4(m.Root[0]) != 0;
            var alid = ToU4(m.Root[1]);
            if (_model.Alarms.TryGetValue(alid, out var al)) al.Enabled = enable;
        }
        return _session.ReplyAsync(m, 4, SecsItem.B(0x00)); // ACKC5
    }

    // ── S6 ──
    private Task S6F15(SecsMessage m)
    {
        // body: CEID（單一）→ S6F16 [DATAID, CEID, reports]
        var ceid = m.Root != null ? ToU4(m.Root) : 0u;
        var reports = _model.CollectionEvents.TryGetValue(ceid, out var ce) ? BuildReports(ce) : SecsItem.L();
        return _session.ReplyAsync(m, 16, SecsItem.L(SecsItem.U4(unchecked(_dataId++)), SecsItem.U4(ceid), reports));
    }

    // 未實作 S/F → S9
    private async Task UnknownAsync(SecsMessage m)
    {
        var shead = SecsItem.B(m.Header);
        if (!SupportedStreams.Contains(m.Stream))
            await _session.SendAsync(new SecsMessage(9, 3, false, shead)); // Unrecognized Stream
        else
            await _session.SendAsync(new SecsMessage(9, 5, false, shead)); // Unrecognized Function
    }

    // ── EQP → Host 主動訊息 ──

    /// <summary>觸發採集事件，送 S6F11 Event Report（W，期待 S6F12）。</summary>
    public async Task<SecsMessage?> TriggerEventAsync(uint ceid)
    {
        if (!_model.CollectionEvents.TryGetValue(ceid, out var ce) || !ce.Enabled) return null;
        if (_model.CommunicationState != GemCommunicationState.Communicating) return null;

        var body = SecsItem.L(SecsItem.U4(unchecked(_dataId++)), SecsItem.U4(ceid), BuildReports(ce));
        return await _session.SendAndWaitAsync(new SecsMessage(6, 11, replyExpected: true, root: body));
    }

    /// <summary>送 S5F1 Alarm Report（W，期待 S5F2）。</summary>
    public async Task<SecsMessage?> SendAlarmAsync(uint alid, bool set)
    {
        if (!_model.Alarms.TryGetValue(alid, out var al) || !al.Enabled) return null;
        al.Set = set;
        var alcd = (byte)(set ? (al.Code | 0x80) : (al.Code & 0x7F)); // bit7 = alarm set
        var body = SecsItem.L(SecsItem.B(alcd), SecsItem.U4(alid), SecsItem.A(al.Text));
        return await _session.SendAndWaitAsync(new SecsMessage(5, 1, replyExpected: true, root: body));
    }

    // ── helpers ──
    private SecsItem BuildReports(CollectionEvent ce)
    {
        var reports = new List<SecsItem>();
        foreach (var rptid in ce.LinkedReportIds)
        {
            if (!_model.Reports.TryGetValue(rptid, out var rpt)) continue;
            var vals = rpt.VarIds.Select(vid => _model.GetVarValue(vid) ?? SecsItem.L());
            reports.Add(SecsItem.L(SecsItem.U4(rptid), SecsItem.L(vals)));
        }
        return SecsItem.L(reports);
    }

    private static List<SecsItem> SelectVars(List<uint> requested, IEnumerable<uint> all, Func<uint, SecsItem> map)
    {
        IEnumerable<uint> targets = requested.Count > 0 ? requested : all.OrderBy(x => x);
        return targets.Select(map).ToList();
    }

    private static string Now() => DateTime.Now.ToString("yyyyMMddHHmmss");

    private static List<uint> NumericIdList(SecsItem? root)
    {
        var result = new List<uint>();
        if (root is null || root.Format != SecsFormat.L) return result;
        foreach (var item in root.Items) result.Add(ToU4(item));
        return result;
    }

    internal static uint ToU4(SecsItem it) => it.Format switch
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
}
