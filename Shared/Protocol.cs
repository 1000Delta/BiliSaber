using System;
using System.Collections.Generic;

namespace BiliSaber;

// In-process UI snapshots. Account cookies stay in the networking component.
public sealed class ChatMessage
{
    public string MessageId { get; set; } = "";
    public long RoomId { get; set; }
    public long SenderId { get; set; }
    public string SenderName { get; set; } = "";
    public string Text { get; set; } = "";
    public long TimestampMs { get; set; }
}

public sealed class StateSnapshot
{
    public long Revision { get; set; }
    public bool SignedIn { get; set; }
    public long UserId { get; set; }
    public string DisplayName { get; set; } = "";
    public long RoomId { get; set; }
    // Unknown / Offline / Live / Round / NoRoom
    public string LiveStatus { get; set; } = "Unknown";
    public bool Connected { get; set; }
    public string Notice { get; set; } = "请在游戏镜像窗口扫码登录";
    public long LastCheckedMs { get; set; }
    public List<ChatMessage> Messages { get; set; } = new List<ChatMessage>();
    public string Draft { get; set; } = "";
    public string[] QuickReplies { get; set; } = { "谢谢大家！", "打完这首回复～", "下一首继续！" };
    public bool PanelVisible => SignedIn && RoomId > 0 && LiveStatus == "Live";
}

public sealed class SendRequest
{
    public string RequestId { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed class SendResult
{
    public string RequestId { get; set; } = "";
    public string Status { get; set; } = "";
    public string Text { get; set; } = "";
}
