namespace SecsGem.Core.Secs2;

/// <summary>SECS-II Format Code（SEMI E5）。值即 6-bit format code。</summary>
public enum SecsFormat : byte
{
    L = 0x00,        // List
    B = 0x08,        // Binary
    Boolean = 0x09,  // Boolean
    A = 0x10,        // ASCII
    J = 0x11,        // JIS-8
    I8 = 0x18,
    I1 = 0x19,
    I2 = 0x1A,
    I4 = 0x1C,
    F8 = 0x20,
    F4 = 0x24,
    U8 = 0x28,
    U1 = 0x29,
    U2 = 0x2A,
    U4 = 0x2C
}

public static class SecsFormatExtensions
{
    /// <summary>單一元素的 byte 數（L 回傳 0）。</summary>
    public static int ElementSize(this SecsFormat f) => f switch
    {
        SecsFormat.L => 0,
        SecsFormat.A or SecsFormat.J or SecsFormat.B or SecsFormat.Boolean or SecsFormat.U1 or SecsFormat.I1 => 1,
        SecsFormat.U2 or SecsFormat.I2 => 2,
        SecsFormat.U4 or SecsFormat.I4 or SecsFormat.F4 => 4,
        SecsFormat.U8 or SecsFormat.I8 or SecsFormat.F8 => 8,
        _ => 1
    };

    public static string Mnemonic(this SecsFormat f) => f.ToString();
}
