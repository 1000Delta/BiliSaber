using Newtonsoft.Json;

namespace BiliSaber.Core;

public sealed class SessionController
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(60);
    private const int SendIntervalMs = 3000;
    private readonly BiliApi api;
    private readonly object gate = new();
    private readonly SemaphoreSlim wake = new(0, 1), sender = new(1, 1);
    private StateSnapshot state = new();
    private CancellationTokenSource? session, connection;
    private Task? loop, connectionTask;
    private SendReceiptTracker? receipt;
    private long lastSend;
    private long generation;
    public event Action<StateSnapshot>? Changed;
    public SessionController(BiliApi api) { this.api = api; }
    public StateSnapshot Snapshot { get { lock (gate) return Clone(state); } }
    private static StateSnapshot Clone(StateSnapshot value) => new() {
        Revision=value.Revision, SignedIn=value.SignedIn, UserId=value.UserId, DisplayName=value.DisplayName, RoomId=value.RoomId,
        LiveStatus=value.LiveStatus, Connected=value.Connected, Notice=value.Notice, LastCheckedMs=value.LastCheckedMs,
        Messages=new(value.Messages), Draft=value.Draft, QuickReplies=value.QuickReplies.ToArray()
    };
    private void Update(Action<StateSnapshot> change)
    {
        StateSnapshot snapshot;
        lock (gate) { long previous=state.Revision; change(state); state.Revision=previous+1; snapshot = Clone(state); }
        Changed?.Invoke(snapshot);
    }
    public void SetDraft(string text) => Update(s => s.Draft = text.Length <= 1000 ? text : text.Substring(0,1000));
    public void SetQuickReplies(string[] replies) => Update(s => s.QuickReplies = replies.Where(t => !string.IsNullOrWhiteSpace(t)).ToArray());
    public async Task StartAsync(CancellationToken ct = default)
    {
        await StopAsync();
        var account = await api.GetAccountAsync(ct);
        session = new CancellationTokenSource();
        Update(s => { s.SignedIn = true; s.UserId = account.Id; s.DisplayName = account.Name; s.Notice = "正在检测直播间"; });
        loop = RunAsync(session.Token);
    }
    public async Task StopAsync()
    {
        generation++;
        session?.Cancel(); connection?.Cancel();
        receipt?.Completion.TrySetCanceled(); receipt = null;
        if (loop != null) { try { await loop; } catch (OperationCanceledException) { } }
        if (connectionTask != null) { try { await connectionTask; } catch (OperationCanceledException) { } }
        session?.Dispose(); session = null; connection?.Dispose(); connection = null;
        loop = null; connectionTask = null;
        while (wake.Wait(0)) { }
        Update(s => { var replies = s.QuickReplies; state = new StateSnapshot { QuickReplies = replies }; });
    }
    private void RequestCheck() { try { wake.Release(); } catch (SemaphoreFullException) { } }
    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            long started=RuntimeClock.Milliseconds;
            try
            {
                var account = await api.GetAccountAsync(ct);
                var room = await api.GetOwnRoomAsync(account.Id, ct);
                ct.ThrowIfCancellationRequested();
                if (room.Status != "Live" || Snapshot.RoomId != room.Id) await StopConnectionAsync();
                Update(s => {
                    if (s.RoomId != room.Id) s.Messages.Clear();
                    s.RoomId=room.Id; s.LiveStatus=room.Status; s.LastCheckedMs=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    s.DisplayName=account.Name; s.UserId=account.Id;
                    s.Notice=room.Status switch { "Offline"=>"未开播；每 60 秒检测一次", "Round"=>"轮播中；每 60 秒检测一次", "NoRoom"=>"当前账号尚无直播间；每 60 秒检测一次", "Live"=>s.Connected?"已连接直播弹幕":"正在连接弹幕", _=>"直播状态未知；60 秒后重试" };
                });
                if (room.Status == "Live" && (connectionTask == null || connectionTask.IsCompleted)) StartConnection(room.Id, account.Id, ct);
            }
            catch (BiliApiException ex) when (ex.Code == -101)
            {
                await StopConnectionAsync();
                Update(s => { s.SignedIn=false; s.LiveStatus="Unknown"; s.Notice="登录已失效，请在游戏镜像窗口重新扫码"; s.Messages.Clear(); s.Draft=""; });
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or BiliApiException or JsonException or OperationCanceledException or InvalidOperationException or KeyNotFoundException)
            {
                await StopConnectionAsync();
                Update(s => { s.LiveStatus="Unknown"; s.Notice="直播状态检测失败；60 秒后重试"; });
            }
            var remaining=PollInterval-TimeSpan.FromMilliseconds(RuntimeClock.Milliseconds-started);
            await wake.WaitAsync(remaining>TimeSpan.Zero?remaining:TimeSpan.Zero, ct);
        }
    }
    private void StartConnection(long room, long user, CancellationToken ct)
    {
        connection = CancellationTokenSource.CreateLinkedTokenSource(ct);
        long epoch = generation;
        var stream = new DanmakuConnection(api);
        stream.Message += message => {
            if (epoch != generation || connection?.IsCancellationRequested != false) return;
            receipt?.Observe(message, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            Update(s => {
                if (s.RoomId != message.RoomId) return;
                if (message.MessageId.Length > 0 && s.Messages.Any(m=>m.MessageId==message.MessageId)) return;
                s.Messages.Add(message);
                if (s.Messages.Count > 100) s.Messages.RemoveRange(0, s.Messages.Count - 100);
            });
        };
        stream.ConnectionChanged += connected => {
            if (epoch != generation) return;
            Update(s => { s.Connected=connected; if (s.LiveStatus=="Live") s.Notice=connected?"已连接直播弹幕":"弹幕连接中断，正在重连"; });
        };
        stream.LiveStateChanged += RequestCheck;
        connectionTask = stream.RunAsync(room, user, connection.Token);
    }
    private async Task StopConnectionAsync()
    {
        connection?.Cancel();
        if (connectionTask != null) { try { await connectionTask; } catch (OperationCanceledException) { } }
        connectionTask = null; connection?.Dispose(); connection = null;
        receipt?.Completion.TrySetCanceled();
        Update(s => s.Connected=false);
    }
    public Task<SendResult> SendAsync(SendRequest command, CancellationToken ct) => SendAsync(command, ct, null);

    public async Task<SendResult?> AnnounceSongAsync(string songName, string levelId, CancellationToken ct)
    {
        var room = Snapshot;
        var activeSession = session;
        if (!room.PanelVisible || !room.Connected || activeSession == null) return null;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct, activeSession.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        string text = await SongAnnouncement.CreateAsync(songName, levelId, deadline.Token);
        return await SendAsync(new SendRequest { RequestId = Guid.NewGuid().ToString(), Text = text }, deadline.Token, room);
    }

    private async Task<SendResult> SendAsync(SendRequest command, CancellationToken ct, StateSnapshot? announcementRoom)
    {
        SendResult Result(string status, string text) => new() { RequestId=command.RequestId, Status=status, Text=text };
        if (!Guid.TryParse(command.RequestId, out _)) return Result("Rejected", "请求编号无效");
        string text = command.Text.Trim();
        if (text.Length == 0 || CodePoints(text) > 100) return Result("Rejected", "请输入 1～100 字；实际字数上限由直播间决定");
        bool manual = announcementRoom == null;
        string draftNotice = manual ? "；草稿已保留" : "";
        if (manual)
        {
            if (!await sender.WaitAsync(0, ct)) return Result("Rejected", "上一条弹幕仍在确认中");
        }
        else await sender.WaitAsync(ct);
        CancellationTokenSource? lifetime = null;
        try
        {
            long remaining = SendIntervalMs - (RuntimeClock.Milliseconds - lastSend);
            if (!manual && lastSend > 0 && remaining > 0) await Task.Delay((int)remaining, ct);
            var snapshot = Snapshot;
            var activeSession = session;
            if (!snapshot.PanelVisible || !snapshot.Connected || activeSession == null) return Result("Rejected", "请先登录并连接正在直播的本人直播间");
            if (manual && lastSend > 0 && remaining > 0) return Result("Rejected", "请稍后再发");
            if (announcementRoom != null && (snapshot.RoomId != announcementRoom.RoomId || snapshot.UserId != announcementRoom.UserId))
                return Result("Rejected", "直播间已切换");
            ct.ThrowIfCancellationRequested();
            lastSend=RuntimeClock.Milliseconds;
            lifetime=CancellationTokenSource.CreateLinkedTokenSource(ct, activeSession.Token);
            var tracker = new SendReceiptTracker(snapshot.RoomId, snapshot.UserId, text, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            receipt=tracker;
            if (manual) SetDraft(text);
            string id;
            try { id=await api.SendAsync(snapshot.RoomId, text, lifetime.Token); }
            catch (BiliApiException ex) { return Result("Rejected", $"B站未接受弹幕（{ex.Code}）" + draftNotice); }
            catch (HttpRequestException) { return Result("Unconfirmed", "网络异常，发送结果未知" + draftNotice + "，不自动重发"); }
            catch (OperationCanceledException) when (!lifetime.IsCancellationRequested) { return Result("Unconfirmed", "发送超时，结果未知" + draftNotice + "，不自动重发"); }
            catch (Exception ex) when (ex is JsonException or IOException or KeyNotFoundException or InvalidOperationException) { return Result("Unconfirmed", "发送响应无法确认" + draftNotice + "，不自动重发"); }
            tracker.Accept(id);
            var timeout = Task.Delay(TimeSpan.FromSeconds(10), lifetime.Token);
            if (await Task.WhenAny(tracker.Completion.Task, timeout) == tracker.Completion.Task && tracker.Completion.Task.Status==TaskStatus.RanToCompletion)
            {
                if (manual) Update(s => { if(s.Draft==text) s.Draft=""; });
                return Result("Confirmed", "已读取到本人弹幕广播");
            }
            return Result("Unconfirmed", "尚未读到匹配广播" + draftNotice + "，不自动重发");
        }
        catch (OperationCanceledException) { return Result("Unconfirmed", "操作中断，发送结果未确认；不自动重发"); }
        finally { receipt=null; lifetime?.Dispose(); sender.Release(); }
    }
    private static int CodePoints(string text) { int count=0; for(int i=0;i<text.Length;i++,count++) if(char.IsHighSurrogate(text[i]) && i+1<text.Length && char.IsLowSurrogate(text[i+1])) i++; return count; }
    public async Task DisposeAsync() { await StopAsync(); await sender.WaitAsync(); sender.Dispose(); wake.Dispose(); }
}
