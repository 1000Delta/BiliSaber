using System.Net.WebSockets;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BiliSaber.Core;

public sealed class DanmakuConnection
{
    private readonly BiliApi api;
    public event Action<ChatMessage>? Message;
    public event Action? LiveStateChanged;
    public event Action<bool>? ConnectionChanged;
    public DanmakuConnection(BiliApi api) { this.api = api; }
    public async Task RunAsync(long room, long user, CancellationToken ct)
    {
        int retries = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var server = await api.GetServerAsync(room, ct);
                using var socket = new ClientWebSocket();
                socket.Options.SetRequestHeader("User-Agent", BiliApi.UserAgent);
                socket.Options.SetRequestHeader("Origin", "https://live.bilibili.com");
                socket.Options.Cookies = api.Cookies;
                await socket.ConnectAsync(server.Url, ct);
                var auth = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { uid = user, roomid = room, protover = DanmakuProtocol.RequestedVersion, platform = "web", type = 2, buvid = server.Buvid, key = server.Token }));
                await socket.SendAsync(new ArraySegment<byte>(DanmakuProtocol.Encode(7, auth)), WebSocketMessageType.Binary, true, ct);
                using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var heartbeat = HeartbeatAsync(socket, lifetime.Token);
                try
                {
                    bool authenticated=false;
                    var buffer = new byte[16384];
                    using var message = new MemoryStream();
                    while (!ct.IsCancellationRequested)
                    {
                        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        deadline.CancelAfter(TimeSpan.FromSeconds(authenticated?75:15));
                        var received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), deadline.Token);
                        if (received.MessageType == WebSocketMessageType.Close) throw new IOException("弹幕连接已关闭");
                        if (received.MessageType != WebSocketMessageType.Binary) throw new InvalidDataException("非二进制弹幕数据");
                        if (message.Length + received.Count > DanmakuProtocol.MaximumBytes) throw new InvalidDataException("弹幕包过大");
                        message.Write(buffer, 0, received.Count);
                        if (!received.EndOfMessage) continue;
                        foreach (var packet in DanmakuProtocol.Decode(message.ToArray()))
                        {
                            if (packet.Operation == 8)
                            {
                                var ack = JObject.Parse(Encoding.UTF8.GetString(packet.Body));
                                if ((int?)ack["code"] != 0) throw new InvalidDataException("弹幕鉴权失败");
                                authenticated=true; retries = 0; ConnectionChanged?.Invoke(true);
                            }
                            if (packet.Operation != 5 || !authenticated) continue;
                            try
                            {
                                var json = JObject.Parse(Encoding.UTF8.GetString(packet.Body));
                                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                                var chat = DanmakuProtocol.ParseMessage(json, room, now);
                                if (chat != null) Message?.Invoke(chat);
                                var cmd = (string?)json["cmd"]??"";
                                if (cmd == "LIVE" || cmd == "PREPARING" || cmd == "ROOM_CHANGE") LiveStateChanged?.Invoke();
                            }
                            catch (JsonException) { /* An unrelated malformed event must not tear down the stream. */ }
                            catch (InvalidOperationException) { }
                            catch (FormatException) { }
                            catch (IndexOutOfRangeException) { }
                        }
                        message.SetLength(0);
                    }
                }
                finally
                {
                    lifetime.Cancel(); socket.Abort();
                    try { await heartbeat; } catch (OperationCanceledException) { } catch (WebSocketException) { }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is HttpRequestException or WebSocketException or IOException or OperationCanceledException or JsonException or BiliApiException or InvalidOperationException or KeyNotFoundException or FormatException)
            { /* Re-fetch endpoint and token; no credential or raw response logging. */ }
            finally { ConnectionChanged?.Invoke(false); }
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, Math.Min(retries++, 5)))), ct);
        }
    }
    private static async Task HeartbeatAsync(ClientWebSocket socket, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await socket.SendAsync(new ArraySegment<byte>(DanmakuProtocol.Encode(2, Array.Empty<byte>())), WebSocketMessageType.Binary, true, ct);
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
        }
        catch { socket.Abort(); throw; }
    }
}
