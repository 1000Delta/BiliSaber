namespace BiliSaber.Core;

// One in-flight send per account. Never treats HTTP acceptance as broadcast confirmation.
public sealed class SendReceiptTracker
{
    private readonly object gate = new();
    private readonly long room, user, startedAt;
    private readonly string text;
    private readonly List<ChatMessage> early = new();
    private bool accepted;
    private string expectedId = "";
    public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public SendReceiptTracker(long room, long user, string text, long startedAt)
    { this.room = room; this.user = user; this.text = text; this.startedAt = startedAt; }
    public void Accept(string messageId)
    {
        lock (gate)
        {
            expectedId = messageId; accepted = true;
            if (early.Any(MatchesId)) Completion.TrySetResult(true);
            early.Clear();
        }
    }
    public void Observe(ChatMessage message, long receivedAt)
    {
        lock (gate)
        {
            if (message.RoomId != room || message.SenderId != user || message.Text != text || receivedAt < startedAt || receivedAt - startedAt > 15000 || message.TimestampMs < startedAt - 2000 || message.TimestampMs > receivedAt + 5000) return;
            if (accepted) { if (MatchesId(message)) Completion.TrySetResult(true); }
            else if (early.Count < 8) early.Add(message);
        }
    }
    private bool MatchesId(ChatMessage message) => expectedId.Length == 0 || message.MessageId.Length == 0 || expectedId == message.MessageId;
}
