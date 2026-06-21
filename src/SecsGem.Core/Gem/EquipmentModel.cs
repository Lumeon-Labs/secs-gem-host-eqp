using System.Collections.Concurrent;
using SecsGem.Core.Secs2;

namespace SecsGem.Core.Gem;

/// <summary>GEM 控制狀態（SEMI E30，簡化為 3 個穩定狀態）。</summary>
public enum GemControlState { Offline, OnlineLocal, OnlineRemote }

/// <summary>GEM 通訊狀態（SEMI E30）。</summary>
public enum GemCommunicationState { NotCommunicating, Communicating }

public sealed class StatusVariable
{
    public uint Id { get; init; }
    public string Name { get; init; } = "";
    public string Units { get; init; } = "";
    public SecsItem Value { get; set; } = SecsItem.A("");
}

public sealed class EquipmentConstant
{
    public uint Id { get; init; }
    public string Name { get; init; } = "";
    public string Units { get; init; } = "";
    public SecsItem Min { get; init; } = SecsItem.A("");
    public SecsItem Max { get; init; } = SecsItem.A("");
    public SecsItem Default { get; init; } = SecsItem.A("");
    public SecsItem Value { get; set; } = SecsItem.A("");
}

public sealed class DataVariable
{
    public uint Id { get; init; }
    public string Name { get; init; } = "";
    public SecsItem Value { get; set; } = SecsItem.A("");
}

/// <summary>採集事件（CEID）。連結一組報表（RPTID）。</summary>
public sealed class CollectionEvent
{
    public uint Id { get; init; }
    public string Name { get; init; } = "";
    public List<uint> LinkedReportIds { get; } = new();
    public bool Enabled { get; set; } = true;
}

/// <summary>報表定義（RPTID）。包含一組 VID（SV 或 DV）。</summary>
public sealed class ReportDefinition
{
    public uint Id { get; init; }
    public List<uint> VarIds { get; } = new();
}

public sealed class AlarmDefinition
{
    public uint Id { get; init; }       // ALID
    public byte Code { get; init; }     // ALCD
    public string Text { get; init; } = ""; // ALTX
    public bool Enabled { get; set; } = true;
    public bool Set { get; set; }       // 目前是否處於 alarm set 狀態
}

/// <summary>
/// GEM 設備模型：持有 SV/EC/DV/CE/報表/警報集合 + 控制/通訊狀態。
/// 執行緒安全（以 ConcurrentDictionary 儲存；簡單欄位以 volatile 語意存取）。
/// </summary>
public sealed class EquipmentModel
{
    public string Mdln { get; set; } = "MDLN-01";
    public string SoftRev { get; set; } = "1.0.0";

    public GemControlState ControlState { get; set; } = GemControlState.OnlineLocal;
    public GemCommunicationState CommunicationState { get; set; } = GemCommunicationState.NotCommunicating;

    public ConcurrentDictionary<uint, StatusVariable> StatusVariables { get; } = new();
    public ConcurrentDictionary<uint, EquipmentConstant> EquipmentConstants { get; } = new();
    public ConcurrentDictionary<uint, DataVariable> DataVariables { get; } = new();
    public ConcurrentDictionary<uint, CollectionEvent> CollectionEvents { get; } = new();
    public ConcurrentDictionary<uint, ReportDefinition> Reports { get; } = new();
    public ConcurrentDictionary<uint, AlarmDefinition> Alarms { get; } = new();

    // ── 變數查值（SV 優先，其次 DV）──
    public SecsItem? GetVarValue(uint vid)
    {
        if (StatusVariables.TryGetValue(vid, out var sv)) return sv.Value;
        if (DataVariables.TryGetValue(vid, out var dv)) return dv.Value;
        return null;
    }

    // ── 報表定義 / 事件連結 / 事件啟用 ──
    public void DefineReport(uint rptid, IEnumerable<uint> vids)
    {
        var r = new ReportDefinition { Id = rptid };
        r.VarIds.AddRange(vids);
        Reports[rptid] = r;
    }

    public void DeleteAllReports() => Reports.Clear();

    public bool LinkEvent(uint ceid, IEnumerable<uint> rptids)
    {
        if (!CollectionEvents.TryGetValue(ceid, out var ce)) return false;
        ce.LinkedReportIds.Clear();
        ce.LinkedReportIds.AddRange(rptids);
        return true;
    }

    public bool EnableEvent(uint ceid, bool enabled)
    {
        if (!CollectionEvents.TryGetValue(ceid, out var ce)) return false;
        ce.Enabled = enabled;
        return true;
    }

    public void EnableAllEvents(bool enabled)
    {
        foreach (var ce in CollectionEvents.Values) ce.Enabled = enabled;
    }
}
