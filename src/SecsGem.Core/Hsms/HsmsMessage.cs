using System.Text;

namespace SecsGem.Core.Hsms;

/// <summary>
/// HSMS 訊息模型，對應 SEMI E37 的 4-byte Length + 10-byte header + body。
/// Header 佈局：[SessionID(2)][Byte2][Byte3][PType(1)][SType(1)][SystemBytes(4)]
///  - Data message（SType=0）：Byte2 = (W-bit &lt;&lt; 7) | Stream；Byte3 = Function。
///  - Control message：Byte2/Byte3 視 SType 而定（如 Select.rsp 的 Byte3 = SelectStatus）。
/// </summary>
public sealed class HsmsMessage
{
    public ushort SessionId { get; init; }
    public byte HeaderByte2 { get; init; }
    public byte HeaderByte3 { get; init; }
    public byte PType { get; init; }
    public byte SType { get; init; }
    public uint SystemBytes { get; init; }

    public byte[] Body { get; init; } = Array.Empty<byte>();

    /// <summary>完整 raw frame（4-byte Length + 10-byte header + body），供 hex dump。</summary>
    public byte[] RawFrame { get; init; } = Array.Empty<byte>();

    // ── 衍生屬性 ──
    public bool IsControl => SType != 0;
    public bool IsData => SType == 0;

    /// <summary>資料訊息的 Stream（僅 SType=0 有意義）。</summary>
    public int Stream => HeaderByte2 & 0x7F;

    /// <summary>資料訊息的 Function（僅 SType=0 有意義）。</summary>
    public int Function => HeaderByte3;

    /// <summary>W-bit：是否要求回覆（僅 SType=0 有意義）。</summary>
    public bool WBit => (HeaderByte2 & 0x80) != 0;

    public string Label => IsControl ? STypeName : $"S{Stream}F{Function}{(WBit ? " W" : "")}";

    public string STypeName => GetSTypeName(SType);

    public static string GetSTypeName(byte sType) => sType switch
    {
        0 => "Data",
        1 => "Select.req",
        2 => "Select.rsp",
        3 => "Deselect.req",
        4 => "Deselect.rsp",
        5 => "Linktest.req",
        6 => "Linktest.rsp",
        7 => "Reject.req",
        9 => "Separate.req",
        _ => $"SType={sType}"
    };

    public string ToHexString()
    {
        if (RawFrame.Length == 0) return string.Empty;
        var sb = new StringBuilder(RawFrame.Length * 3);
        foreach (var b in RawFrame)
        {
            sb.Append(b.ToString("X2"));
            sb.Append(' ');
        }
        return sb.ToString().TrimEnd();
    }
}
