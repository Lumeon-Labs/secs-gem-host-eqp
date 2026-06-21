using System.Buffers.Binary;
using System.Text;

namespace SecsGem.Core.Secs2;

/// <summary>
/// SECS-II 資料項目（SEMI E5）。支援 List 與所有純量型別，純量可為多元素陣列
/// （例如 &lt;U4 1 2 3&gt; 為長度 12 bytes 的 U4 陣列）。
/// 純量內部以 big-endian raw bytes 儲存，存取時依 ElementSize 切分。
/// </summary>
public sealed class SecsItem
{
    public SecsFormat Format { get; }

    private readonly List<SecsItem>? _items;   // L
    private readonly byte[] _raw;              // 非 L 的 raw bytes

    private SecsItem(SecsFormat format, List<SecsItem> items)
    {
        Format = format;
        _items = items;
        _raw = Array.Empty<byte>();
    }

    private SecsItem(SecsFormat format, byte[] raw)
    {
        Format = format;
        _raw = raw;
    }

    /// <summary>List 子項目（非 L 時為空集合）。</summary>
    public IReadOnlyList<SecsItem> Items => _items ?? (IReadOnlyList<SecsItem>)Array.Empty<SecsItem>();

    /// <summary>原始 bytes（L 時無意義）。</summary>
    public byte[] RawData => _raw;

    /// <summary>元素數量：L=子項目數；A/J=字元數；其餘=raw 長度 / 元素大小。</summary>
    public int Count => Format == SecsFormat.L
        ? Items.Count
        : Format.ElementSize() == 0 ? 0 : _raw.Length / Format.ElementSize();

    public SecsItem this[int index] => Items[index];

    // ── Factories ──
    public static SecsItem L(IEnumerable<SecsItem> items) => new(SecsFormat.L, new List<SecsItem>(items));
    public static SecsItem L(params SecsItem[] items) => new(SecsFormat.L, new List<SecsItem>(items));

    public static SecsItem A(string value) => new(SecsFormat.A, Encoding.ASCII.GetBytes(value ?? string.Empty));
    public static SecsItem B(params byte[] data) => new(SecsFormat.B, (byte[])(data ?? Array.Empty<byte>()).Clone());
    public static SecsItem Boolean(params bool[] values)
    {
        var raw = new byte[values.Length];
        for (var i = 0; i < values.Length; i++) raw[i] = values[i] ? (byte)1 : (byte)0;
        return new SecsItem(SecsFormat.Boolean, raw);
    }

    public static SecsItem U1(params byte[] values) => new(SecsFormat.U1, (byte[])values.Clone());
    public static SecsItem I1(params sbyte[] values)
    {
        var raw = new byte[values.Length];
        for (var i = 0; i < values.Length; i++) raw[i] = (byte)values[i];
        return new SecsItem(SecsFormat.I1, raw);
    }

    public static SecsItem U2(params ushort[] values) => Pack(SecsFormat.U2, values.Length, 2, (s, i) => BinaryPrimitives.WriteUInt16BigEndian(s, values[i]));
    public static SecsItem U4(params uint[] values) => Pack(SecsFormat.U4, values.Length, 4, (s, i) => BinaryPrimitives.WriteUInt32BigEndian(s, values[i]));
    public static SecsItem U8(params ulong[] values) => Pack(SecsFormat.U8, values.Length, 8, (s, i) => BinaryPrimitives.WriteUInt64BigEndian(s, values[i]));
    public static SecsItem I2(params short[] values) => Pack(SecsFormat.I2, values.Length, 2, (s, i) => BinaryPrimitives.WriteInt16BigEndian(s, values[i]));
    public static SecsItem I4(params int[] values) => Pack(SecsFormat.I4, values.Length, 4, (s, i) => BinaryPrimitives.WriteInt32BigEndian(s, values[i]));
    public static SecsItem I8(params long[] values) => Pack(SecsFormat.I8, values.Length, 8, (s, i) => BinaryPrimitives.WriteInt64BigEndian(s, values[i]));
    public static SecsItem F4(params float[] values) => Pack(SecsFormat.F4, values.Length, 4, (s, i) => BinaryPrimitives.WriteSingleBigEndian(s, values[i]));
    public static SecsItem F8(params double[] values) => Pack(SecsFormat.F8, values.Length, 8, (s, i) => BinaryPrimitives.WriteDoubleBigEndian(s, values[i]));

    private static SecsItem Pack(SecsFormat fmt, int count, int size, Action<byte[], int> writeAt)
    {
        var raw = new byte[count * size];
        for (var i = 0; i < count; i++)
        {
            var slice = new byte[size];
            writeAt(slice, i);
            Buffer.BlockCopy(slice, 0, raw, i * size, size);
        }
        return new SecsItem(fmt, raw);
    }

    /// <summary>由原始 bytes 直接建立純量項目（供 Decoder 使用）。</summary>
    internal static SecsItem FromRaw(SecsFormat format, byte[] raw) => new(format, raw);

    // ── Accessors ──
    public string GetAscii() { Assert(SecsFormat.A); return Encoding.ASCII.GetString(_raw); }
    public byte[] GetBinary() { Assert(SecsFormat.B); return (byte[])_raw.Clone(); }

    public bool[] GetBooleans()
    {
        Assert(SecsFormat.Boolean);
        var r = new bool[_raw.Length];
        for (var i = 0; i < _raw.Length; i++) r[i] = _raw[i] != 0;
        return r;
    }
    public bool GetBoolean() => GetBooleans()[0];

    public byte[] GetU1s() { Assert(SecsFormat.U1); return (byte[])_raw.Clone(); }
    public byte GetU1() => GetU1s()[0];
    public sbyte[] GetI1s() { Assert(SecsFormat.I1); var r = new sbyte[_raw.Length]; for (var i = 0; i < _raw.Length; i++) r[i] = (sbyte)_raw[i]; return r; }
    public sbyte GetI1() => GetI1s()[0];

    public ushort[] GetU2s() => Unpack(SecsFormat.U2, 2, s => BinaryPrimitives.ReadUInt16BigEndian(s));
    public ushort GetU2() => GetU2s()[0];
    public uint[] GetU4s() => Unpack(SecsFormat.U4, 4, s => BinaryPrimitives.ReadUInt32BigEndian(s));
    public uint GetU4() => GetU4s()[0];
    public ulong[] GetU8s() => Unpack(SecsFormat.U8, 8, s => BinaryPrimitives.ReadUInt64BigEndian(s));
    public ulong GetU8() => GetU8s()[0];
    public short[] GetI2s() => Unpack(SecsFormat.I2, 2, s => BinaryPrimitives.ReadInt16BigEndian(s));
    public short GetI2() => GetI2s()[0];
    public int[] GetI4s() => Unpack(SecsFormat.I4, 4, s => BinaryPrimitives.ReadInt32BigEndian(s));
    public int GetI4() => GetI4s()[0];
    public long[] GetI8s() => Unpack(SecsFormat.I8, 8, s => BinaryPrimitives.ReadInt64BigEndian(s));
    public long GetI8() => GetI8s()[0];
    public float[] GetF4s() => Unpack(SecsFormat.F4, 4, s => BinaryPrimitives.ReadSingleBigEndian(s));
    public float GetF4() => GetF4s()[0];
    public double[] GetF8s() => Unpack(SecsFormat.F8, 8, s => BinaryPrimitives.ReadDoubleBigEndian(s));
    public double GetF8() => GetF8s()[0];

    private T[] Unpack<T>(SecsFormat fmt, int size, Func<byte[], T> read)
    {
        Assert(fmt);
        var n = _raw.Length / size;
        var r = new T[n];
        for (var i = 0; i < n; i++)
        {
            var slice = new byte[size];
            Buffer.BlockCopy(_raw, i * size, slice, 0, size);
            r[i] = read(slice);
        }
        return r;
    }

    private void Assert(SecsFormat expected)
    {
        if (Format != expected)
            throw new InvalidOperationException($"SECS-II 型別不符：期待 {expected}，實際 {Format}");
    }

    // ── 顯示（SML） ──
    public string ToSml() { var sb = new StringBuilder(); WriteSml(sb, 0); return sb.ToString(); }

    private void WriteSml(StringBuilder sb, int depth)
    {
        var indent = new string(' ', depth * 2);
        if (Format == SecsFormat.L)
        {
            sb.Append(indent).Append("<L [").Append(Items.Count).Append(']');
            if (Items.Count == 0) { sb.Append('>'); return; }
            sb.Append('\n');
            foreach (var c in Items) { c.WriteSml(sb, depth + 1); sb.Append('\n'); }
            sb.Append(indent).Append('>');
        }
        else
        {
            sb.Append(indent).Append('<').Append(Format.Mnemonic()).Append(' ').Append(ScalarText()).Append('>');
        }
    }

    private string ScalarText() => Format switch
    {
        SecsFormat.A => $"\"{GetAscii()}\"",
        SecsFormat.J => $"\"{Encoding.ASCII.GetString(_raw)}\"",
        SecsFormat.B => BitConverter.ToString(_raw).Replace("-", " "),
        SecsFormat.Boolean => string.Join(" ", GetBooleans().Select(b => b ? "T" : "F")),
        SecsFormat.U1 => string.Join(" ", GetU1s()),
        SecsFormat.U2 => string.Join(" ", GetU2s()),
        SecsFormat.U4 => string.Join(" ", GetU4s()),
        SecsFormat.U8 => string.Join(" ", GetU8s()),
        SecsFormat.I1 => string.Join(" ", GetI1s()),
        SecsFormat.I2 => string.Join(" ", GetI2s()),
        SecsFormat.I4 => string.Join(" ", GetI4s()),
        SecsFormat.I8 => string.Join(" ", GetI8s()),
        SecsFormat.F4 => string.Join(" ", GetF4s()),
        SecsFormat.F8 => string.Join(" ", GetF8s()),
        _ => BitConverter.ToString(_raw)
    };

    public override string ToString() => ToSml();
}
