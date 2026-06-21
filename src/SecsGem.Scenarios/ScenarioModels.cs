using System.Text.Json;
using SecsGem.Core.Gem;
using SecsGem.Core.Secs2;

namespace SecsGem.Scenarios;

/// <summary>場景檔（JSON）。equipment 設定 EQP 模型，steps 為依序執行的動作。</summary>
public sealed class ScenarioFile
{
    public string Name { get; set; } = "scenario";
    public string? Description { get; set; }
    public EquipmentConfig Equipment { get; set; } = new();
    public List<StepDef> Steps { get; set; } = new();
}

public sealed class EquipmentConfig
{
    public string? Mdln { get; set; }
    public string? SoftRev { get; set; }
    public List<VarDef>? Svids { get; set; }
    public List<VarDef>? Dvids { get; set; }
    public List<EcDef>? Ecids { get; set; }
    public List<CeDef>? Ceids { get; set; }
    public List<AlarmDef>? Alarms { get; set; }

    public EquipmentModel BuildModel()
    {
        var m = new EquipmentModel();
        if (!string.IsNullOrWhiteSpace(Mdln)) m.Mdln = Mdln!;
        if (!string.IsNullOrWhiteSpace(SoftRev)) m.SoftRev = SoftRev!;

        foreach (var s in Svids ?? new())
            m.StatusVariables[s.Id] = new StatusVariable { Id = s.Id, Name = s.Name ?? "", Units = s.Units ?? "", Value = s.ValueItem() };
        foreach (var d in Dvids ?? new())
            m.DataVariables[d.Id] = new DataVariable { Id = d.Id, Name = d.Name ?? "", Value = d.ValueItem() };
        foreach (var e in Ecids ?? new())
            m.EquipmentConstants[e.Id] = new EquipmentConstant
            {
                Id = e.Id, Name = e.Name ?? "", Units = e.Units ?? "",
                Min = e.Item(e.Min), Max = e.Item(e.Max), Default = e.Item(e.Default), Value = e.Item(e.Value ?? e.Default)
            };
        foreach (var c in Ceids ?? new())
        {
            var ce = new CollectionEvent { Id = c.Id, Name = c.Name ?? "" };
            if (c.LinkedReports != null) ce.LinkedReportIds.AddRange(c.LinkedReports);
            m.CollectionEvents[c.Id] = ce;
        }
        foreach (var a in Alarms ?? new())
            m.Alarms[a.Id] = new AlarmDefinition { Id = a.Id, Code = a.Code, Text = a.Text ?? "", Enabled = a.Enabled };
        return m;
    }
}

public sealed class VarDef
{
    public uint Id { get; set; }
    public string? Name { get; set; }
    public string? Units { get; set; }
    public JsonElement? Value { get; set; }
    public SecsItem ValueItem() => SmlJson.ToItemOrNull(Value) ?? SecsItem.A("");
}

public sealed class EcDef
{
    public uint Id { get; set; }
    public string? Name { get; set; }
    public string? Units { get; set; }
    public JsonElement? Min { get; set; }
    public JsonElement? Max { get; set; }
    public JsonElement? Default { get; set; }
    public JsonElement? Value { get; set; }
    public SecsItem Item(JsonElement? e) => SmlJson.ToItemOrNull(e) ?? SecsItem.A("");
}

public sealed class CeDef
{
    public uint Id { get; set; }
    public string? Name { get; set; }
    public List<uint>? LinkedReports { get; set; }
}

public sealed class AlarmDef
{
    public uint Id { get; set; }
    public byte Code { get; set; }
    public string? Text { get; set; }
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// 單一步驟。Op：send / trigger-event / set-alarm / expect-event / expect-alarm / delay。
/// </summary>
public sealed class StepDef
{
    public string Op { get; set; } = "send";
    public string? Desc { get; set; }
    public string? Sxf { get; set; }          // "S1F13"
    public bool Wbit { get; set; } = true;
    public JsonElement? Body { get; set; }
    public string? Expect { get; set; }        // 期待回覆 SxFy
    public uint Ceid { get; set; }
    public uint Alid { get; set; }
    public bool Set { get; set; } = true;
    public int DelayMs { get; set; }
    public List<AssertDef>? Asserts { get; set; }
}

/// <summary>對回覆/事件 body 的斷言。Path 為以點分隔的索引（如 "1.0.1"）。</summary>
public sealed class AssertDef
{
    public string Path { get; set; } = "";
    public string? Ascii { get; set; }
    public long? U4 { get; set; }
    public int? Bin { get; set; }     // 比較第 0 個 byte
}
