using SecsGem.Core.Secs2;
using Xunit;

namespace SecsGem.Core.Tests;

public class Secs2CodecTests
{
    [Fact]
    public void RoundTrip_all_scalar_formats()
    {
        var root = SecsItem.L(
            SecsItem.A("HELLO"),
            SecsItem.B(0x01, 0xFF, 0x80),
            SecsItem.Boolean(true, false, true),
            SecsItem.U1(0, 255),
            SecsItem.U2(0, 65535),
            SecsItem.U4(0, uint.MaxValue),
            SecsItem.U8(0, ulong.MaxValue),
            SecsItem.I1(-128, 127),
            SecsItem.I2(short.MinValue, short.MaxValue),
            SecsItem.I4(int.MinValue, int.MaxValue),
            SecsItem.I8(long.MinValue, long.MaxValue),
            SecsItem.F4(3.14f, -1.5f),
            SecsItem.F8(2.718281828, -0.0));

        var decoded = Secs2Codec.Decode(Secs2Codec.Encode(root))!;

        Assert.Equal(SecsFormat.L, decoded.Format);
        Assert.Equal(13, decoded.Count);
        Assert.Equal("HELLO", decoded[0].GetAscii());
        Assert.Equal(new byte[] { 0x01, 0xFF, 0x80 }, decoded[1].GetBinary());
        Assert.Equal(new[] { true, false, true }, decoded[2].GetBooleans());
        Assert.Equal(new byte[] { 0, 255 }, decoded[3].GetU1s());
        Assert.Equal(new ushort[] { 0, 65535 }, decoded[4].GetU2s());
        Assert.Equal(new uint[] { 0, uint.MaxValue }, decoded[5].GetU4s());
        Assert.Equal(new ulong[] { 0, ulong.MaxValue }, decoded[6].GetU8s());
        Assert.Equal(new sbyte[] { -128, 127 }, decoded[7].GetI1s());
        Assert.Equal(new short[] { short.MinValue, short.MaxValue }, decoded[8].GetI2s());
        Assert.Equal(new[] { int.MinValue, int.MaxValue }, decoded[9].GetI4s());
        Assert.Equal(new[] { long.MinValue, long.MaxValue }, decoded[10].GetI8s());
        Assert.Equal(new[] { 3.14f, -1.5f }, decoded[11].GetF4s());
        Assert.Equal(new[] { 2.718281828, -0.0 }, decoded[12].GetF8s());
    }

    [Fact]
    public void RoundTrip_nested_and_empty_lists()
    {
        var root = SecsItem.L(
            SecsItem.L(SecsItem.U4(1), SecsItem.A("x")),
            SecsItem.L());

        var d = Secs2Codec.Decode(Secs2Codec.Encode(root))!;
        Assert.Equal(2, d.Count);
        Assert.Equal(2, d[0].Count);
        Assert.Equal(1u, d[0][0].GetU4());
        Assert.Equal("x", d[0][1].GetAscii());
        Assert.Equal(0, d[1].Count);
    }

    [Fact]
    public void Multi_element_numeric_array_preserved()
    {
        var item = SecsItem.U4(10, 20, 30, 40);
        var d = Secs2Codec.Decode(Secs2Codec.Encode(item))!;
        Assert.Equal(4, d.Count);
        Assert.Equal(new uint[] { 10, 20, 30, 40 }, d.GetU4s());
    }

    [Fact]
    public void Two_byte_length_field_for_long_ascii()
    {
        var s = new string('A', 300);   // >255 → 需 2-byte length
        var d = Secs2Codec.Decode(Secs2Codec.Encode(SecsItem.A(s)))!;
        Assert.Equal(s, d.GetAscii());
        Assert.Equal(300, d.Count);
    }

    [Fact]
    public void Empty_body_decodes_to_null()
    {
        Assert.Null(Secs2Codec.Decode(Array.Empty<byte>()));
        Assert.Null(Secs2Codec.Decode(null));
    }

    [Fact]
    public void Decode_unknown_format_code_throws()
    {
        // formatCode 0x3F 未定義；(0x3F<<2)|1 = 0xFD, length=1, 1 data byte
        var bad = new byte[] { 0xFD, 0x01, 0x00 };
        Assert.Throws<InvalidDataException>(() => Secs2Codec.Decode(bad));
    }

    [Fact]
    public void Decode_truncated_data_throws()
    {
        // A (0x10<<2|1=0x41), length=5, 但只有 2 bytes
        var bad = new byte[] { 0x41, 0x05, 0x41, 0x42 };
        Assert.Throws<InvalidDataException>(() => Secs2Codec.Decode(bad));
    }

    [Fact]
    public void Decode_numeric_length_not_multiple_of_element_throws()
    {
        // U2 (0x2A<<2|1=0xA9), length=3（非 2 的倍數）
        var bad = new byte[] { 0xA9, 0x03, 0x00, 0x01, 0x02 };
        Assert.Throws<InvalidDataException>(() => Secs2Codec.Decode(bad));
    }

    [Fact]
    public void Format_mismatch_accessor_throws()
    {
        var item = SecsItem.U4(1);
        Assert.Throws<InvalidOperationException>(() => item.GetAscii());
    }
}
