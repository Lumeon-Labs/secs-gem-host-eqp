using System.Buffers.Binary;

namespace SecsGem.Core.Hsms;

/// <summary>
/// 從 stream 讀取完整 HSMS 訊息。TCP 為串流協定：單次 Read 不保證完整訊息，
/// 此類負責累積 bytes，並套用 T8 字元間隔逾時。
/// </summary>
public sealed class HsmsMessageParser
{
    private const int LengthFieldSize = 4;
    private const int HeaderSize = 10;
    public const int MaxMessageBytes = 1024 * 1024; // 1 MB 上限

    /// <summary>
    /// 讀取一個完整 HSMS 訊息。
    /// T8 逾時 → TimeoutException；對方關閉 → IOException；Length 異常 → InvalidDataException。
    /// </summary>
    public async Task<HsmsMessage> ReadMessageAsync(Stream stream, TimeSpan t8Timeout, CancellationToken ct)
    {
        var lengthBuf = new byte[LengthFieldSize];
        // Length 欄位的「第一個 byte」是 idle 等待下一個訊息的起點，不可套用 T8（否則閒置連線會被誤判逾時而斷線）。
        // 一旦訊息開始（收到任何 byte）才以 T8 約束字元間隔。
        await ReadExactAsync(stream, lengthBuf, t8Timeout, ct, t8FromStart: false);

        var bodyLength = (int)BinaryPrimitives.ReadUInt32BigEndian(lengthBuf);

        if (bodyLength < HeaderSize)
            throw new InvalidDataException($"HSMS Length {bodyLength} 小於 header 最小長度 {HeaderSize}");
        if (bodyLength > MaxMessageBytes)
            throw new InvalidDataException($"HSMS Length {bodyLength} 超過上限 {MaxMessageBytes}");

        var messageBuf = new byte[bodyLength];
        // 已在訊息中（length 已收到）→ 全程套用 T8 字元間隔逾時。
        await ReadExactAsync(stream, messageBuf, t8Timeout, ct, t8FromStart: true);

        var rawFrame = new byte[LengthFieldSize + bodyLength];
        Buffer.BlockCopy(lengthBuf, 0, rawFrame, 0, LengthFieldSize);
        Buffer.BlockCopy(messageBuf, 0, rawFrame, LengthFieldSize, bodyLength);

        var sessionId = BinaryPrimitives.ReadUInt16BigEndian(messageBuf.AsSpan(0));
        var headerByte2 = messageBuf[2];
        var headerByte3 = messageBuf[3];
        var pType = messageBuf[4];
        var sType = messageBuf[5];
        var systemBytes = BinaryPrimitives.ReadUInt32BigEndian(messageBuf.AsSpan(6));

        var bodySize = bodyLength - HeaderSize;
        var bodyData = bodySize > 0 ? messageBuf[HeaderSize..] : Array.Empty<byte>();

        return new HsmsMessage
        {
            SessionId = sessionId,
            HeaderByte2 = headerByte2,
            HeaderByte3 = headerByte3,
            PType = pType,
            SType = sType,
            SystemBytes = systemBytes,
            Body = bodyData,
            RawFrame = rawFrame
        };
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, TimeSpan t8Timeout, CancellationToken ct, bool t8FromStart)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            // 訊息尚未開始的第一個 byte（t8FromStart=false 且 offset=0）→ 無限等待（僅受 ct 約束）；
            // 其餘 → 套用 T8 字元間隔逾時。
            var applyT8 = t8FromStart || offset > 0;

            int bytesRead;
            if (applyT8)
            {
                using var t8Cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                t8Cts.CancelAfter(t8Timeout);
                try
                {
                    bytesRead = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), t8Cts.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TimeoutException($"T8 字元間隔逾時：已讀 {offset}/{buffer.Length} bytes");
                }
            }
            else
            {
                bytesRead = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct);
            }

            if (bytesRead == 0)
                throw new IOException("對方關閉連線（Read 回傳 0）");

            offset += bytesRead;
        }
    }
}
