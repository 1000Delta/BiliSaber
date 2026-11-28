using System.ComponentModel;
using Newtonsoft.Json;

namespace BiliSaber.Core;

public sealed class LoginCoordinator
{
    private readonly BiliApi api;
    private readonly CookieStore store;
    private readonly CookieStore? legacy;
    private readonly string directory;
    private readonly object gate=new();
    private readonly CancellationTokenSource lifetime=new();
    private CancellationTokenSource? operation;
    private Task worker=Task.CompletedTask;
    private int busy;
    private bool[][]? matrix;
    private bool qrLoginActive;
    private string message="";
    public SessionController Controller { get; }
    public bool Busy=>Volatile.Read(ref busy)!=0;
    public bool[][]? Matrix { get { lock(gate) return matrix; } }
    public bool IsQrLoginActive { get { lock(gate) return qrLoginActive; } }
    public string Message { get { lock(gate) return message; } }
    public LoginCoordinator(string directory,string? legacyDirectory=null,BiliApi? testApi=null)
    {
        this.directory=directory; api=testApi??new BiliApi(); store=new CookieStore(directory);
        if(legacyDirectory!=null && !string.Equals(Path.GetFullPath(directory),Path.GetFullPath(legacyDirectory),StringComparison.OrdinalIgnoreCase)) legacy=new CookieStore(legacyDirectory);
        Controller=new SessionController(api);
    }
    private void SetStatus(string text,bool[][]? qr=null) { lock(gate) { message=text; matrix=qr; } }
    private void Begin(Func<CancellationToken,Task> action,bool qrLogin=false)
    {
        if(lifetime.IsCancellationRequested || Interlocked.CompareExchange(ref busy,1,0)!=0) return;
        lock(gate) { qrLoginActive=qrLogin; matrix=null; }
        operation=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token=operation.Token;
        worker=Task.Run(async()=>{
            try { await action(token).ConfigureAwait(false); }
            catch(OperationCanceledException) { SetStatus("已取消扫码"); }
            catch(Exception ex) when(ex is HttpRequestException or IOException or UnauthorizedAccessException or Win32Exception or JsonException or BiliApiException or InvalidOperationException or FormatException or System.Reflection.TargetInvocationException)
            { SetStatus("操作未完成，请重试（"+ex.GetType().Name+"）"); }
            finally { lock(gate) { qrLoginActive=false; matrix=null; } operation?.Dispose(); operation=null; Interlocked.Exchange(ref busy,0); }
        });
    }
    public void Restore()=>Begin(async ct=>{
        SetStatus("正在恢复登录状态…");
        var replies=Path.Combine(directory,"replies.json");
        if(File.Exists(replies)) Controller.SetQuickReplies(JsonConvert.DeserializeObject<string[]>(File.ReadAllText(replies))??Array.Empty<string>());
        if(store.Exists) store.Load(api.Cookies); else legacy?.Load(api.Cookies);
        if(api.Cookies.GetCookies(new Uri("https://api.bilibili.com/"))["SESSDATA"]==null) { SetStatus("请点击“扫码登录”，用 B站 App 扫描二维码"); return; }
        try { await Controller.StartAsync(ct).ConfigureAwait(false); SetStatus(SaveSession()?"已恢复登录":"已恢复登录，但无法保存到本实例"); }
        catch(BiliApiException ex) when(ex.Code==-101) { api.ClearCookies(); SetStatus("登录已失效，请重新扫码"); }
    });
    public void StartQrLogin()=>Begin(async ct=>{
        SetStatus("正在生成登录二维码…"); await Controller.StopAsync().ConfigureAwait(false); api.ClearCookies(); store.Delete(); legacy?.Delete();
        var qr=await api.CreateQrAsync(ct).ConfigureAwait(false);
        var code=QrEncoder.Encode(qr.Url);
        SetStatus("请用哔哩哔哩 App 扫码，并在手机上确认登录",code);
        long expires=RuntimeClock.Milliseconds+180000;
        while(RuntimeClock.Milliseconds<expires)
        {
            int status=await api.PollQrAsync(qr.Key,ct).ConfigureAwait(false);
            if(status==0)
            {
                ct.ThrowIfCancellationRequested(); await Controller.StartAsync(ct).ConfigureAwait(false);
                SetStatus(SaveSession()?"扫码登录成功":"已登录，但凭据未保存；下次启动需要重新扫码"); return;
            }
            if(status==86038) { SetStatus("二维码已过期，请重新生成"); return; }
            if(status!=86101 && status!=86090) { SetStatus("扫码状态异常（"+status+"），请重新生成"); return; }
            SetStatus(status==86090?"已扫码，请在手机上确认登录":"等待扫码，请使用哔哩哔哩 App",code);
            await Task.Delay(2000,ct).ConfigureAwait(false);
        }
        SetStatus("二维码已过期，请重新生成");
    },true);
    private bool SaveSession()
    {
        try { store.Save(api.ExportCookies()); return true; }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or Win32Exception) { return false; }
    }
    public void CancelLogin() { lock(gate) { qrLoginActive=false; matrix=null; try { operation?.Cancel(); } catch(ObjectDisposedException) { } } }
    public void Logout()=>Begin(async ct=>{ await Controller.StopAsync().ConfigureAwait(false); api.ClearCookies(); store.Delete(); legacy?.Delete(); SetStatus("已退出账号"); });
    public bool SaveReplies(string[] replies)
    {
        string path = Path.Combine(directory, "replies.json");
        string temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(temp, JsonConvert.SerializeObject(replies));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
            Controller.SetQuickReplies(replies);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
    public async Task DisposeAsync()
    {
        lifetime.Cancel(); CancelLogin(); await worker.ConfigureAwait(false); await Controller.DisposeAsync().ConfigureAwait(false); api.Dispose(); lifetime.Dispose();
    }
}
