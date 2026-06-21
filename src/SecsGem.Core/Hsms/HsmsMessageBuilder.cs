using System.Buffers.Binary;

namespace SecsGem.Core.Hsms;

/// <summary>
/// 組合 HSMS 訊息 byte frame 的純函式集合（無狀態）。
/// HSMS Length 欄位為 big-endian（network byte order），長度 = 10-byte header + body。
/// </summary>
public static class HsmsMessageBuilder
{
    public const int HeaderBytes = 10;
    public const ushort ControlSessionId = 0xFFFF;

    /// <summary>組合 HSMS control message（無 body，Length=10）。</summary>
    private static byte[] BuildControlFrame(byte sType,
        ushort sessionId = ControlSessionId, byte headerByte2 = 0, byte headerByte3 = 0, uint systemBytes = 0)
    {
        var frame = new byte[4 + HeaderBytes];
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(0), HeaderBytes);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4), sessionId);
        frame[6] = headerByte2;
        frame[7] = headerByte3;
        frame[8] = 0;       // PType = 0 (SECS-II)
        frame[9] = sType;
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(10), systemBytes);
        return frame;
    }

    public static byte[] BuildSelectReq(uint systemBytes) =>
        BuildControlFrame(1, systemBytes: systemBytes);

    /// <param name="selectStatus">0=OK, 1=Busy, 2=Already in use, 3=Not ready, 4=Connect exhausted</param>
    public static byte[] BuildSelectRsp(uint systemBytes, byte selectStatus = 0) =>
        BuildControlFrame(2, headerByte3: selectStatus, systemBytes: systemBytes);

    public static byte[] BuildDeselectReq(uint systemBytes) =>
        BuildControlFrame(3, systemBytes: systemBytes);

    public static byte[] BuildDeselectRsp(uint systemBytes, byte status = 0) =>
        BuildControlFrame(4, headerByte3: status, systemBytes: systemBytes);

    public static byte[] BuildLinktestReq(uint systemBytes) =>
        BuildControlFrame(5, systemBytes: systemBytes);

    public static byte[] BuildLinktestRsp(uint systemBytes) =>
        BuildControlFrame(6, systemBytes: systemBytes);

    /// <param name="sTypeRef">被 Reject 的 SType / PType 值（放在 Byte2）</param>
    /// <param name="reason">1=SType not supported, 2=PType not supported, 3=Transaction not open, 4=Entity not selected</param>
    public static byte[] BuildRejectReq(uint systemBytes, byte sTypeRef, byte reason = 1) =>
        BuildControlFrame(7, headerByte2: sTypeRef, headerByte3: reason, systemBytes: systemBytes);

    public static byte[] BuildSeparateReq(uint systemBytes) =>
        BuildControlFrame(9, systemBytes: systemBytes);

    /// <summary>
    /// 組合 SECS-II 資料訊息 frame（SType=0）。
    /// Byte2 = (W-bit &lt;&lt; 7) | Stream；Byte3 = Function；SessionID = Device ID。
    /// </summary>
    public static byte[] BuildDataFrame(ushort deviceId, byte stream, byte function, bool wbit, uint systemBytes, byte[] body)
    {
        body ??= Array.Empty<byte>();
        var length = HeaderBytes + body.Length;
        var frame = new byte[4 + length];
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(0), (uint)length);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4), deviceId);
        frame[6] = (byte)((wbit ? 0x80 : 0x00) | (stream & 0x7F));
        frame[7] = function;
        frame[8] = 0;   // PType = 0 (SECS-II)
        frame[9] = 0;   // SType = 0 (Data)
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(10), systemBytes);
        if (body.Length > 0)
            Buffer.BlockCopy(body, 0, frame, 4 + HeaderBytes, body.Length);
        return frame;
    }
}
