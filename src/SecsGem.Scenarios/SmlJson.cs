using System.Text.Json;
using SecsGem.Core.Secs2;

namespace SecsGem.Scenarios;

/// <summary>
/// SECS-II 項目的 JSON 表示法（單鍵物件）：
///   {"L":[ ... ]} / {"A":"text"} / {"B":[1,255]} / {"Boolean":[true,false]}
///   {"U4":[1,2,3]} 或 {"U4":1} / {"I2":-3} / {"F4":1.5} ... 其餘數值型別同理。
/// </summary>
public static class SmlJson
{
    public static SecsItem ToItem(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw new FormatException($"SECS-II JSON 項目必須是單鍵物件，實際 {e.ValueKind}");

        var prop = e.EnumerateObject().First();
        var key = prop.Name.ToUpperInvariant();
        var v = prop.Value;

        return key switch
        {
            "L" => SecsItem.L(v.EnumerateArray().Select(ToItem)),
            "A" => SecsItem.A(v.GetString() ?? ""),
            "B" => SecsItem.B(Bytes(v)),
            "BOOLEAN" or "BOOL" => SecsItem.Boolean(Bools(v)),
            "U1" => SecsItem.U1(Bytes(v)),
            "U2" => SecsItem.U2(Nums(v, x => (ushort)x)),
            "U4" => SecsItem.U4(Nums(v, x => (uint)x)),
            "U8" => SecsItem.U8(Nums(v, x => (ulong)x)),
            "I1" => SecsItem.I1(Nums(v, x => (sbyte)x)),
            "I2" => SecsItem.I2(Nums(v, x => (short)x)),
            "I4" => SecsItem.I4(Nums(v, x => (int)x)),
            "I8" => SecsItem.I8(Nums(v, x => x)),
            "F4" => SecsItem.F4(Floats(v, x => (float)x)),
            "F8" => SecsItem.F8(Floats(v, x => x)),
            _ => throw new FormatException($"未知 SECS-II 格式鍵：{prop.Name}")
        };
    }

    public static SecsItem? ToItemOrNull(JsonElement? e) =>
        e is { ValueKind: JsonValueKind.Object } je ? ToItem(je) : null;

    private static byte[] Bytes(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.String)
        {
            var hex = v.GetString()!.Replace(" ", "").Replace("-", "");
            var r = new byte[hex.Length / 2];
            for (var i = 0; i < r.Length; i++) r[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return r;
        }
        return v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Select(x => (byte)x.GetInt32()).ToArray()
            : new[] { (byte)v.GetInt32() };
    }

    private static bool[] Bools(JsonElement v) =>
        v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Select(x => x.GetBoolean()).ToArray()
            : new[] { v.GetBoolean() };

    private static T[] Nums<T>(JsonElement v, Func<long, T> conv) =>
        v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Select(x => conv(x.GetInt64())).ToArray()
            : new[] { conv(v.GetInt64()) };

    private static T[] Floats<T>(JsonElement v, Func<double, T> conv) =>
        v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Select(x => conv(x.GetDouble())).ToArray()
            : new[] { conv(v.GetDouble()) };
}
