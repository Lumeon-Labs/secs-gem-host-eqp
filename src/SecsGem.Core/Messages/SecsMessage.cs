using SecsGem.Core.Secs2;

namespace SecsGem.Core.Messages;

/// <summary>
/// SECS-II 訊息（SxFy）。封裝 Stream/Function/W-bit/SystemBytes/DeviceId 與 body 根項目。
/// 奇數 Function = primary（請求）、偶數 Function = secondary（回覆）。
/// </summary>
public sealed class SecsMessage
{
    public int Stream { get; }
    public int Function { get; }

    /// <summary>W-bit：是否要求回覆。</summary>
    public bool ReplyExpected { get; }

    /// <summary>交易識別碼（同一交易的 request/reply 相同）。發送時由 Session 指派。</summary>
    public uint SystemBytes { get; set; }

    public ushort DeviceId { get; set; }

    /// <summary>收到訊息的 10-byte MHEAD（供 S9 錯誤訊息 SHEAD 回填）；自送訊息為空。</summary>
    public byte[] Header { get; set; } = Array.Empty<byte>();

    public SecsItem? Root { get; }

    public SecsMessage(int stream, int function, bool replyExpected = false, SecsItem? root = null, ushort deviceId = 0)
    {
        Stream = stream;
        Function = function;
        ReplyExpected = replyExpected;
        Root = root;
        DeviceId = deviceId;
    }

    public bool IsPrimary => Function % 2 == 1;
    public bool IsSecondary => Function != 0 && Function % 2 == 0;
    public string Sxfy => $"S{Stream}F{Function}";
    public string Label => $"{Sxfy}{(ReplyExpected ? " W" : "")}";

    public override string ToString() => Root is null ? Label : $"{Label}\n{Root.ToSml()}";
}
