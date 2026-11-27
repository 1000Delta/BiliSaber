using System.Net;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BiliSaber.Core;

public sealed class BiliApiException : Exception
{
    public int Code { get; }
    public BiliApiException(int code) : base($"B站接口返回 {code}") { Code=code; }
}
public sealed class Account { public long Id { get; } public string Name { get; } public Account(long id,string name) { Id=id; Name=name; } }
public sealed class Room { public long Id { get; } public string Status { get; } public Room(long id,string status) { Id=id; Status=status; } }
public sealed class QrLogin { public string Key { get; } public string Url { get; } public QrLogin(string key,string url) { Key=key; Url=url; } }
public sealed class DanmakuServer
{
    public Uri Url { get; } public string Token { get; } public string Buvid { get; }
    public DanmakuServer(Uri url,string token,string buvid) { Url=url; Token=token; Buvid=buvid; }
}

public sealed class BiliApi : IDisposable
{
    public const string UserAgent="Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
    public CookieContainer Cookies { get; }=new();
    private readonly HttpClient http;
    private string wbiKey="";
    public BiliApi(HttpMessageHandler? testHandler=null)
    {
        http=new HttpClient(testHandler??new HttpClientHandler { CookieContainer=Cookies,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate });
        http.Timeout=TimeSpan.FromSeconds(15); http.MaxResponseContentBufferSize=2*1024*1024;
        http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        http.DefaultRequestHeaders.Referrer=new Uri("https://live.bilibili.com/");
    }
    public async Task<JObject> GetAsync(string url,CancellationToken ct)
    {
        using var response=await http.GetAsync(url,ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var root=JObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        ct.ThrowIfCancellationRequested(); Check(root);
        return root["data"] as JObject ?? throw new InvalidDataException("B站响应缺少数据");
    }
    private static void Check(JObject root)
    {
        int code=(int?)root["code"]??throw new InvalidDataException("B站响应缺少状态码");
        if(code!=0) throw new BiliApiException(code);
    }
    public async Task<QrLogin> CreateQrAsync(CancellationToken ct)
    {
        var data=await GetAsync("https://passport.bilibili.com/x/passport-login/web/qrcode/generate",ct).ConfigureAwait(false);
        var url=(string?)data["url"]??""; var uri=new Uri(url);
        if(uri.Scheme!="https" || !(uri.Host=="bilibili.com" || uri.Host.EndsWith(".bilibili.com",StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("二维码不是 B站登录地址");
        return new QrLogin((string?)data["qrcode_key"]??throw new InvalidDataException("缺少二维码标识"),url);
    }
    public async Task<int> PollQrAsync(string key,CancellationToken ct)
    {
        var data=await GetAsync("https://passport.bilibili.com/x/passport-login/web/qrcode/poll?qrcode_key="+Uri.EscapeDataString(key),ct).ConfigureAwait(false);
        return (int?)data["code"]??-1;
    }
    public async Task<Account> GetAccountAsync(CancellationToken ct)
    {
        var data=await GetAsync("https://api.bilibili.com/x/web-interface/nav",ct).ConfigureAwait(false);
        if((bool?)data["isLogin"]!=true) throw new BiliApiException(-101);
        if(data["wbi_img"] is JObject wbi) wbiKey=WbiSigning.Mixin((string)wbi["img_url"]!, (string)wbi["sub_url"]!);
        return new Account((long?)data["mid"]??throw new InvalidDataException("缺少用户标识"),(string?)data["uname"]??"");
    }
    public async Task<Room> GetOwnRoomAsync(long userId,CancellationToken ct)
    {
        var data=await GetAsync("https://api.live.bilibili.com/room/v1/Room/getRoomInfoOld?mid="+userId,ct).ConfigureAwait(false);
        if((int?)data["roomStatus"]==0) return new Room(0,"NoRoom");
        long id=(long?)data["roomid"]??0;
        return id==0?new Room(0,"NoRoom"):await GetRoomAsync(id,ct).ConfigureAwait(false);
    }
    public async Task<Room> GetRoomAsync(long roomId,CancellationToken ct)
    {
        var data=await GetAsync("https://api.live.bilibili.com/room/v1/Room/get_info?room_id="+roomId,ct).ConfigureAwait(false);
        return new Room((long?)data["room_id"]??roomId,(int?)data["live_status"] switch { 0=>"Offline",1=>"Live",2=>"Round",_=>"Unknown" });
    }
    public async Task<DanmakuServer> GetServerAsync(long roomId,CancellationToken ct)
    {
        string? buvid=Cookies.GetCookies(new Uri("https://www.bilibili.com/"))["buvid3"]?.Value;
        if(string.IsNullOrEmpty(buvid))
        {
            var finger=await GetAsync("https://api.bilibili.com/x/frontend/finger/spi",ct).ConfigureAwait(false);
            buvid=(string?)finger["b_3"]??"";
            Cookies.Add(new Cookie("buvid3",buvid,"/",".bilibili.com"){Secure=true});
        }
        if(wbiKey.Length!=32) throw new InvalidOperationException("请重新验证账号登录状态");
        var query=WbiSigning.Sign(new Dictionary<string,string>{{"id",roomId.ToString()},{"type","0"}},wbiKey,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var data=await GetAsync("https://api.live.bilibili.com/xlive/web-room/v1/index/getDanmuInfo?"+query,ct).ConfigureAwait(false);
        if(!(data["host_list"] is JArray hosts) || hosts.Count==0) throw new InvalidDataException("未获得弹幕服务器");
        var server=hosts[0]; string host=(string?)server["host"]??"";
        if(!host.EndsWith(".bilibili.com",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("弹幕服务器域名无效");
        return new DanmakuServer(new Uri($"wss://{host}:{(int?)server["wss_port"]??443}/sub"),(string?)data["token"]??"",buvid!);
    }
    public async Task<string> SendAsync(long roomId,string text,CancellationToken ct)
    {
        string? csrf=Cookies.GetCookies(new Uri("https://api.live.bilibili.com/"))["bili_jct"]?.Value;
        if(string.IsNullOrEmpty(csrf)) throw new BiliApiException(-101);
        using var content=new FormUrlEncodedContent(new Dictionary<string,string> {
            {"roomid",roomId.ToString()},{"msg",text},{"csrf",csrf!},{"csrf_token",csrf!},
            {"color","16777215"},{"fontsize","25"},{"mode","1"},{"bubble","0"},{"rnd",DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString()}
        });
        using var response=await http.PostAsync("https://api.live.bilibili.com/msg/send",content,ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var json=JObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        ct.ThrowIfCancellationRequested(); Check(json);
        if(json["data"] is JObject data)
        {
            if((int?)data["status"] is int status && status!=0) throw new BiliApiException(status);
            var extra=(string?)data["mode_info"]?["extra"];
            if(!string.IsNullOrEmpty(extra)) { try { return (string?)JObject.Parse(extra!)["id_str"]??""; } catch(JsonException) { } }
        }
        return "";
    }
    public Cookie[] ExportCookies()
    {
        var found=new Dictionary<string,Cookie>();
        foreach(string host in new[]{"https://www.bilibili.com/","https://api.bilibili.com/","https://passport.bilibili.com/","https://api.live.bilibili.com/"})
            foreach(Cookie cookie in Cookies.GetCookies(new Uri(host))) found[cookie.Domain+"\n"+cookie.Path+"\n"+cookie.Name]=cookie;
        return found.Values.ToArray();
    }
    public void ClearCookies() { foreach(var cookie in ExportCookies()) cookie.Expired=true; wbiKey=""; }
    public void Dispose()=>http.Dispose();
}

public static class WbiSigning
{
    private static readonly int[] Order={46,47,18,2,53,8,23,32,15,50,10,31,58,3,45,35,27,43,5,49,33,9,42,19,29,28,14,39,12,38,41,13};
    public static string Mixin(string image,string sub)
    {
        string key=Path.GetFileNameWithoutExtension(new Uri(image).AbsolutePath)+Path.GetFileNameWithoutExtension(new Uri(sub).AbsolutePath);
        if(key.Length<64) throw new InvalidDataException("WBI 密钥格式无效");
        return new string(Order.Select(i=>key[i]).ToArray());
    }
    public static string Sign(IDictionary<string,string> values,string key,long timestamp)
    {
        var all=new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach(var pair in values) all[pair.Key]=new string(pair.Value.Where(c=>"!'()*".IndexOf(c)<0).ToArray());
        all["wts"]=timestamp.ToString();
        string query=string.Join("&",all.Select(p=>WebUtility.UrlEncode(p.Key)+"="+WebUtility.UrlEncode(p.Value)));
        using var md5=MD5.Create();
        string hash=BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(query+key))).Replace("-","").ToLowerInvariant();
        return query+"&w_rid="+hash;
    }
}
