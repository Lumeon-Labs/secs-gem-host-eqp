namespace SecsGem.Core.Secs2;

/// <summary>
/// SECS-II 編解碼（SEMI E5）。
/// Item header：[FormatByte][LengthByte(s)...][Data...]
///   FormatByte = (formatCode &lt;&lt; 2) | numLengthBytes（numLengthBytes ∈ {1,2,3}）
///   List 的 Length = 子項目數；純量的 Length = 資料 byte 數。
/// </summary>
public static class Secs2Codec
{
    private const int MaxDepth = 64;

    public static byte[] Encode(SecsItem? root)
    {
        if (root is null) return Array.Empty<byte>();
        var ms = new MemoryStream();
        EncodeItem(ms, root);
        return ms.ToArray();
    }

    private static void EncodeItem(MemoryStream ms, SecsItem item)
    {
        if (item.Format == SecsFormat.L)
        {
            WriteHeader(ms, item.Format, item.Items.Count);
            foreach (var child in item.Items) EncodeItem(ms, child);
        }
        else
        {
            var data = item.RawData;
            WriteHeader(ms, item.Format, data.Length);
            ms.Write(data, 0, data.Length);
        }
    }

    private static void WriteHeader(MemoryStream ms, SecsFormat format, int length)
    {
        // SECS-II 長度欄位最多 3 bytes（0xFFFFFF）；超過會被截斷，須先擋下而非靜默產生錯誤訊息。
        if (length < 0 || length > 0xFFFFFF)
            throw new InvalidDataException($"SECS-II 項目長度 {length} 超過 3-byte 長度欄位上限 (0xFFFFFF)");

        var numLenBytes = length <= 0xFF ? 1 : length <= 0xFFFF ? 2 : 3;
        var formatByte = (byte)(((byte)format << 2) | numLenBytes);
        ms.WriteByte(formatByte);
        if (numLenBytes == 3) ms.WriteByte((byte)((length >> 16) & 0xFF));
        if (numLenBytes >= 2) ms.WriteByte((byte)((length >> 8) & 0xFF));
        ms.WriteByte((byte)(length & 0xFF));
    }

    /// <summary>解碼 body bytes。空 body 回傳 null。格式錯誤丟 InvalidDataException。</summary>
    public static SecsItem? Decode(byte[]? body)
    {
        if (body is null || body.Length == 0) return null;
        var pos = 0;
        var item = DecodeItem(body, ref pos, 0);
        if (pos != body.Length)
            throw new InvalidDataException($"SECS-II 解碼後尚有剩餘 bytes：pos={pos}/{body.Length}");
        return item;
    }

    private static SecsItem DecodeItem(byte[] buf, ref int pos, int depth)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException($"SECS-II 巢狀深度超過上限 {MaxDepth}");
        if (pos >= buf.Length)
            throw new InvalidDataException($"SECS-II 解碼超出邊界，pos={pos}");

        var formatByte = buf[pos++];
        var numLenBytes = formatByte & 0x03;
        var formatCode = (byte)(formatByte >> 2);

        if (numLenBytes == 0)
            throw new InvalidDataException($"SECS-II numLengthBytes=0（非法），pos={pos - 1}");
        if (!Enum.IsDefined(typeof(SecsFormat), formatCode))
            throw new InvalidDataException($"SECS-II 未知 Format Code 0x{formatCode:X2}，pos={pos - 1}");

        if (pos + numLenBytes > buf.Length)
            throw new InvalidDataException($"SECS-II length 欄位超出邊界，pos={pos}");

        var length = 0;
        for (var i = 0; i < numLenBytes; i++) length = (length << 8) | buf[pos++];

        var format = (SecsFormat)formatCode;
        if (format == SecsFormat.L)
        {
            var children = new List<SecsItem>(length);
            for (var i = 0; i < length; i++) children.Add(DecodeItem(buf, ref pos, depth + 1));
            return SecsItem.L(children);
        }

        if (pos + length > buf.Length)
            throw new InvalidDataException($"SECS-II 資料長度超出邊界：need {length}, remain {buf.Length - pos}");

        var elemSize = format.ElementSize();
        if (elemSize > 0 && length % elemSize != 0)
            throw new InvalidDataException($"SECS-II {format} 長度 {length} 非元素大小 {elemSize} 的倍數");

        var data = new byte[length];
        Buffer.BlockCopy(buf, pos, data, 0, length);
        pos += length;
        return SecsItem.FromRaw(format, data);
    }
}
