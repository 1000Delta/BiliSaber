using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text;
using BiliSaber;
using BiliSaber.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

try
{
if(args.Contains("--probe"))
{
    using var api=new BiliApi(); using var ct=new CancellationTokenSource(TimeSpan.FromSeconds(30));
    var qr=await api.CreateQrAsync(ct.Token); var matrix=QrEncoder.Encode(qr.Url);
    Console.WriteLine("QR endpoint and embedded QR encoder OK; matrix="+matrix.Length+"x"+matrix.Length+". Login URL/token not logged.");
    Console.WriteLine("QR initial status: "+await api.PollQrAsync(qr.Key,ct.Token)+" (no scan, no login, no message sent)."); return;
}
int passed=0;
void Check(bool value,string name) { if(!value) throw new Exception(name); passed++; Console.WriteLine("PASS "+name); }
void Bad(Action action,string name) { try { action(); } catch(InvalidDataException) { Check(true,name); return; } throw new Exception(name); }
Check(SessionController.PollInterval==TimeSpan.FromSeconds(60),"Offline polling interval is exactly 60 seconds");
Check(DanmakuProtocol.RequestedVersion==2,"Game requests zlib protocol without external Brotli runtime");
const string songHash = "0123456789ABCDEF0123456789ABCDEF01234567";
Check(SongAnnouncement.GetHash("custom_level_" + songHash) == songHash &&
    SongAnnouncement.GetHash("custom_level_" + songHash + " WIP") == songHash, "Custom level IDs yield the exact BeatSaver hash");
Check(SongAnnouncement.GetHash("OSTLevel") == null &&
    SongAnnouncement.GetHash("custom_level_" + songHash + "x") == null, "Official and malformed level IDs skip BeatSaver");
Check(SongAnnouncement.Format("  新\n歌  ", "ABC12") == "[!bsr abc12] 新 歌" &&
    SongAnnouncement.Format("官方谱面", null) == "官方谱面", "Song announcements include the map key when available");
var longAnnouncement = SongAnnouncement.Format("123456😀很长的歌名", "abcde");
Check(longAnnouncement == "[!bsr abcde] 123456…" && longAnnouncement.Length <= 20,
    "Long titles fit one danmaku and preserve the map key and Unicode characters");
var shownUser=AccountPresentation.Format(new StateSnapshot{SignedIn=true,DisplayName="测试昵称",UserId=42,RoomId=123,LiveStatus="Live"});
Check(shownUser.Contains("昵称：测试昵称")&&shownUser.Contains("UID：42"),"Signed-in account page shows current nickname and UID");
Check(shownUser.Contains("直播间：123")&&shownUser.Contains("状态：直播中"),"Signed-in account page shows room and live state");
Check(!AccountPresentation.Format(new StateSnapshot{SignedIn=false,DisplayName="Old user",UserId=42}).Contains("Old user"),"Signed-out account page never shows stale user information");
Check(AccountPresentation.Format(new StateSnapshot{SignedIn=true,LiveStatus="NoRoom"}).Contains("未开通"),"Account with no live room is described explicitly");
Check(!MirrorQrVisibility.ShouldShow(false,true,false,true,true),"Startup and session restore never show a mirror overlay");
Check(!MirrorQrVisibility.ShouldShow(true,false,false,true,true),"No mirror overlay while the QR code is still being generated");
Check(MirrorQrVisibility.ShouldShow(true,true,false,true,true),"Explicit game-UI login shows only the available QR");
Check(!MirrorQrVisibility.ShouldShow(true,true,true,true,true),"Login success hides the QR immediately");
Check(!MirrorQrVisibility.ShouldShow(true,true,false,false,true),"Leaving the management page hides the QR");
Check(!MirrorQrVisibility.ShouldShow(true,true,false,true,false),"Gameplay hides the QR");
foreach(string status in new[]{"Unknown","Offline","Round","NoRoom"}) Check(!new StateSnapshot{SignedIn=true,RoomId=123,LiveStatus=status}.PanelVisible,"Hidden: "+status);
Check(!new StateSnapshot{SignedIn=false,RoomId=123,LiveStatus="Live"}.PanelVisible,"Signed-out panel hidden");
Check(new StateSnapshot{SignedIn=true,RoomId=123,LiveStatus="Live"}.PanelVisible,"Live panel visible even without messages");
Check(DanmakuColor.Hue(42,"原昵称")==DanmakuColor.Hue(42,"新昵称")&&
    DanmakuColor.Hue(42,"同名")!=DanmakuColor.Hue(43,"同名"),
    "Danmaku colors follow the UID even when nicknames change or match");
Check(DanmakuColor.Hue(0,"观众甲")!=DanmakuColor.Hue(0,"观众乙"),
    "Danmaku without a UID fall back to a stable nickname color");

string key=WbiSigning.Mixin("https://i0.hdslb.com/bfs/wbi/7cd084941338484aae1ad9425b84077c.png","https://i0.hdslb.com/bfs/wbi/4932caff0ff746eab6f01bf08b70ac45.png");
Check(key=="ea1db124af3c7062474693fa704f4ff8","WBI key fixture");
Check(WbiSigning.Sign(new Dictionary<string,string>{{"foo","114"},{"bar","514"},{"zab","1919810"}},key,1702204169)=="bar=514&foo=114&wts=1702204169&zab=1919810&w_rid=8f6f2b5b3d485fe1886cec6a0be8c5d4","WBI signature fixture");
Check(WbiSigning.Sign(new Dictionary<string,string>{{"x","a! b'()*"}},key,1).StartsWith("wts=1&x=a+b&"),"WBI filtering and URL encoding");
byte[] body=Encoding.UTF8.GetBytes("{\"cmd\":\"LIVE\"}"),plain=DanmakuProtocol.Encode(5,Encoding.UTF8.GetBytes("{\"cmd\":\"LIVE\"}"));
Check(DanmakuProtocol.Decode(plain.Concat(plain).ToArray()).Count==2,"Concatenated packets");
byte[] v2=Array.Empty<byte>();
foreach(ushort version in new ushort[]{2,3})
{
    using var memory=new MemoryStream();
    using(Stream compressor=version==2?new ZLibStream(memory,CompressionLevel.SmallestSize,true):new BrotliStream(memory,CompressionLevel.SmallestSize,true)) compressor.Write(plain.Concat(plain).ToArray());
    byte[] frame=DanmakuProtocol.Encode(5,memory.ToArray()); BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(6),version);
    var decoded=DanmakuProtocol.Decode(frame); Check(decoded.Count==2&&decoded[0].Body.SequenceEqual(body),"Compressed packets v"+version);
    if(version==2) v2=frame;
}
Bad(()=>DanmakuProtocol.Decode(new byte[15]),"Truncated header rejected");
var broken=plain.ToArray(); BinaryPrimitives.WriteUInt32BigEndian(broken,15); Bad(()=>DanmakuProtocol.Decode(broken),"Invalid length rejected");
var checksum=v2.ToArray(); checksum[checksum.Length-1]^=1; Bad(()=>DanmakuProtocol.Decode(checksum),"zlib checksum validated on Mono-compatible path");
using(var compressed=new MemoryStream())
{
    using(var z=new ZLibStream(compressed,CompressionLevel.SmallestSize,true)) z.Write(new byte[DanmakuProtocol.MaximumBytes+1]);
    var frame=DanmakuProtocol.Encode(5,compressed.ToArray()); BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(6),2); Bad(()=>DanmakuProtocol.Decode(frame),"Decompression budget enforced");
}
var json=JObject.Parse("{\"cmd\":\"DANMU_MSG:4:0:2:2:2:0\",\"info\":[[0,1,25,16777215,1700000000000],\"你好 <size=999>\",[42,\"小电视\"]]}");
var chat=DanmakuProtocol.ParseMessage(json,123,1700000000500)!;
Check(chat.RoomId==123&&chat.SenderId==42&&chat.Text=="你好 <size=999>"&&chat.TimestampMs==1700000000000,"Web danmaku parsed as plain text");
ChatMessage Echo(long room=123,long user=42,string text="你好",long stamp=10000,string id="id-1")=>new(){RoomId=room,SenderId=user,Text=text,TimestampMs=stamp,MessageId=id};
var tracker=new SendReceiptTracker(123,42,"你好",10000);
tracker.Observe(Echo(user:99),10100); tracker.Observe(Echo(room:999),10100); tracker.Observe(Echo(text:"其他"),10100); tracker.Observe(Echo(stamp:1),10100); tracker.Accept("id-1");
Check(!tracker.Completion.Task.IsCompleted,"Wrong room/user/text and old broadcasts rejected");
tracker.Observe(Echo(id:"wrong-id"),10100); Check(!tracker.Completion.Task.IsCompleted,"Wrong message ID rejected");
tracker.Observe(Echo(),10100); Check(tracker.Completion.Task.IsCompletedSuccessfully,"Matching broadcast confirms send");
var early=new SendReceiptTracker(123,42,"你好",10000); early.Observe(Echo(),10050); Check(!early.Completion.Task.IsCompleted,"Early broadcast waits for HTTP acceptance"); early.Accept("id-1"); Check(early.Completion.Task.IsCompletedSuccessfully,"Early broadcast retained");
var noEcho=new SendReceiptTracker(123,42,"你好",10000); noEcho.Accept(""); Check(!noEcho.Completion.Task.IsCompleted,"HTTP acceptance alone never confirms send"); noEcho.Observe(Echo(id:""),10100); Check(noEcho.Completion.Task.IsCompletedSuccessfully,"UID/text/time fallback");
var late=new SendReceiptTracker(123,42,"你好",10000); late.Accept(""); late.Observe(Echo(stamp:30000),30000); Check(!late.Completion.Task.IsCompleted,"Late broadcast rejected");

var fakeApi = new FakeApi();
using(var api=new BiliApi(fakeApi))
{
    var controller=new SessionController(api);
    try
    {
        await controller.StartAsync(); var snapshot=controller.Snapshot;
        Check(snapshot.SignedIn&&snapshot.RoomId==123&&snapshot.LiveStatus=="Offline"&&!snapshot.PanelVisible,"Direct in-process login discovers own offline room");
        controller.SetDraft("中文草稿"); Check(controller.Snapshot.Draft=="中文草稿"&&controller.Snapshot.Revision>snapshot.Revision,"Draft changes synchronously without IPC race");
        var rejected=await controller.SendAsync(new SendRequest{RequestId=Guid.NewGuid().ToString(),Text="你好"},default); Check(rejected.Status=="Rejected","Offline send rejected before HTTP");
        Check(await controller.AnnounceSongAsync("新歌", "custom_level_" + songHash, default) == null &&
            controller.Snapshot.Draft == "中文草稿", "An offline song start skips network and keeps the manual draft");
        // Simulate a live room and its echo without opening a real Bilibili WebSocket.
        var state = (StateSnapshot)typeof(SessionController).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
        state.LiveStatus = "Live";
        state.Connected = true;
        api.Cookies.Add(new Cookie("bili_jct", "fixture", "/", ".bilibili.com"));
        fakeApi.ObserveSend = async request =>
        {
            var form = WebUtility.UrlDecode(await request.Content!.ReadAsStringAsync());
            Check(form.Split('&').Contains("msg=官方谱面") && controller.Snapshot.Draft == "中文草稿",
                "An automatic announcement posts to chat without taking over the draft");
            controller.SetDraft("官方谱面");
            var receipt = (SendReceiptTracker)typeof(SessionController).GetField("receipt", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller)!;
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            receipt.Observe(Echo(text: "官方谱面", stamp: now, id: ""), now);
        };
        var announcement = await controller.AnnounceSongAsync("官方谱面", "OSTLevel", default);
        Check(announcement?.Status == "Confirmed" && controller.Snapshot.Draft == "官方谱面",
            "A confirmed announcement leaves a matching manual draft intact");
        await controller.StopAsync(); Check(!controller.Snapshot.SignedIn&&controller.Snapshot.Draft=="","Logout clears UI state");
    }
    finally { await controller.DisposeAsync(); }
}
bool[][] qrMatrix=QrEncoder.Encode("https://passport.bilibili.com/");
Check(qrMatrix.Length>=29&&qrMatrix.All(row=>row.Length==qrMatrix.Length),"Embedded QR library creates square modules");
Check(qrMatrix.Take(4).All(row=>row.All(pixel=>!pixel)),"QR quiet zone retained");
Check(qrMatrix[4][4]&&!qrMatrix[5][5]&&qrMatrix[6][6],"QR finder pattern orientation");

string directory=Path.Combine(AppContext.BaseDirectory,"test-session-"+Guid.NewGuid().ToString("N"));
try
{
    var store=new CookieStore(directory); using var api=new BiliApi(new FakeApi());
    api.Cookies.Add(new Cookie("SESSDATA","synthetic-test-secret","/",".bilibili.com"){Secure=true,HttpOnly=true});
    store.Save(api.ExportCookies()); Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(directory,"account.session"))).Contains("synthetic-test-secret"),"DPAPI keeps session encrypted");
    var restored=new CookieContainer(); store.Load(restored); Check(restored.GetCookies(new Uri("https://api.bilibili.com/"))["SESSDATA"]?.Value=="synthetic-test-secret","Mono-compatible cookie export and DPAPI restore");
    store.Save(api.ExportCookies()); Check(store.Exists,"Encrypted credentials replaced atomically");
    api.ClearCookies(); Check(api.ExportCookies().Length==0,"Logout clears in-memory cookies");
    store.Delete(); Check(!store.Exists,"Logout deletes stored credential");
    var coordinator=new LoginCoordinator(directory,null,new BiliApi(new FakeApi())); coordinator.Restore();
    for(int i=0;i<50&&coordinator.Busy;i++) await Task.Delay(20);
    Check(!coordinator.Busy&&!coordinator.Controller.Snapshot.SignedIn&&coordinator.Matrix==null&&!coordinator.IsQrLoginActive,"No saved session is ready without an automatic QR overlay");
    var originalPresets=new[]{"一","二","三","四","五"};
    Check(coordinator.SaveReplies(originalPresets)&&coordinator.Controller.Snapshot.QuickReplies.SequenceEqual(originalPresets),
        "The preset list keeps more than three replies");
    var editedPresets=new[]{"一","改过的回复","四","五"};
    Check(coordinator.SaveReplies(editedPresets),"Preset edits replace the existing file");
    await coordinator.DisposeAsync();
    async Task WaitUntil(Func<bool> condition)
    {
        for(int i=0;i<200&&!condition();i++) await Task.Delay(10);
        if(!condition()) throw new Exception("Login lifecycle fixture timed out");
    }
    var restoredPresets=new LoginCoordinator(directory,null,new BiliApi(new FakeApi()));
    restoredPresets.Restore();
    await WaitUntil(()=>!restoredPresets.Busy);
    Check(restoredPresets.Controller.Snapshot.QuickReplies.SequenceEqual(editedPresets),
        "Edited and deleted presets survive a restart in the saved order");
    await restoredPresets.DisposeAsync();
    File.Delete(Path.Combine(directory,"replies.json"));
    var waiting=new LoginCoordinator(directory,null,new BiliApi(new QrApi(86101)));
    waiting.StartQrLogin(); await WaitUntil(()=>waiting.Matrix!=null);
    Check(waiting.IsQrLoginActive&&waiting.Busy,"Explicit login owns a live QR session");
    waiting.CancelLogin();
    Check(!waiting.IsQrLoginActive&&waiting.Matrix==null,"Cancel removes QR synchronously before network task finishes");
    await waiting.DisposeAsync();
    foreach(int outcome in new[]{86038,0,-999})
    {
        var login=new LoginCoordinator(directory,null,new BiliApi(new QrApi(outcome)));
        login.StartQrLogin(); await WaitUntil(()=>!login.Busy);
        Check(login.Matrix==null&&!login.IsQrLoginActive,"QR cleared on terminal polling outcome "+outcome);
        Check(login.Controller.Snapshot.SignedIn==(outcome==0),"Account state matches polling outcome "+outcome);
        await login.DisposeAsync(); new CookieStore(directory).Delete();
    }
}
finally { if(Directory.Exists(directory)) Directory.Delete(directory); }

string? pluginPath=args.FirstOrDefault(a=>a.EndsWith("BiliSaber.dll",StringComparison.OrdinalIgnoreCase));
if(pluginPath!=null)
{
    using(var metadata=Mono.Cecil.AssemblyDefinition.ReadAssembly(Path.GetFullPath(pluginPath)))
    {
        var manifest=metadata.MainModule.Resources.OfType<Mono.Cecil.EmbeddedResource>().Single(r=>r.Name.EndsWith(".manifest.json",StringComparison.Ordinal));
        string manifestNamespace=manifest.Name.Substring(0,manifest.Name.Length-".manifest.json".Length);
        var entries=metadata.MainModule.Types.Where(t=>t.Namespace==manifestNamespace&&t.CustomAttributes.Any(a=>a.AttributeType.FullName=="IPA.PluginAttribute")).ToArray();
        Check(entries.Length==1,"BSIPA discovers exactly one entry class in the manifest namespace");
        using var reader=new StreamReader(manifest.GetResourceStream()); var jsonManifest=JObject.Parse(reader.ReadToEnd());
        Check((string?)jsonManifest["gameVersion"]=="1.40.8"&&entries[0].Methods.Any(m=>m.CustomAttributes.Any(a=>a.AttributeType.FullName=="IPA.OnStartAttribute")),"BSIPA entry has an OnStart callback and matches game version");
        var refs=metadata.MainModule.Types.SelectMany(t=>t.Methods).Where(m=>m.HasBody).SelectMany(m=>m.Body.Instructions).Select(i=>i.Operand).OfType<Mono.Cecil.MethodReference>().ToArray();
        Check(refs.Any(m=>m.Name=="RegisterButton"&&m.DeclaringType.FullName=="BeatSaberMarkupLanguage.MenuButtons.MenuButtons")&&!refs.Any(m=>m.Name=="AddSettingsMenu"),"Entry uses main-menu Mods list and never registers with Mod Settings");
        var guiCalls=refs.Where(m=>m.DeclaringType.FullName is "UnityEngine.GUI" or "UnityEngine.GUILayout").ToArray();
        Check(guiCalls.Length>0&&guiCalls.All(m=>m.Name=="DrawTexture"),"Mirror rendering contains no windows, buttons, text inputs or other interaction");
        var resource=metadata.MainModule.Resources.OfType<Mono.Cecil.EmbeddedResource>().Single(r=>r.Name=="BiliSaber.Management.bsml");
        using var layoutReader=new StreamReader(resource.GetResourceStream()); var layout=System.Xml.Linq.XDocument.Parse(layoutReader.ReadToEnd());
        string gameDir=args.LastOrDefault(a=>Directory.Exists(Path.Combine(a,"Plugins")))??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"BSManager","BSInstances","1.40.8");
        using var bsml=Mono.Cecil.AssemblyDefinition.ReadAssembly(Path.Combine(gameDir,"Plugins","BSML.dll"));
        IEnumerable<string> TagAliases(Mono.Cecil.TypeDefinition tag)
        {
            var getter=tag.Methods.FirstOrDefault(m=>m.HasBody&&m.Name=="get_Aliases"); if(getter==null) yield break;
            foreach(var instruction in getter.Body.Instructions.Where(i=>i.OpCode.Code==Mono.Cecil.Cil.Code.Ldstr)) yield return (string)instruction.Operand;
            var fields=getter.Body.Instructions.Select(i=>i.Operand).OfType<Mono.Cecil.FieldReference>().Select(f=>f.FullName).ToArray();
            foreach(var constructor in tag.Methods.Where(m=>m.IsConstructor&&m.HasBody))
            {
                var instructions=constructor.Body.Instructions;
                for(int end=0;end<instructions.Count;end++)
                {
                    if(instructions[end].OpCode.Code!=Mono.Cecil.Cil.Code.Stfld||instructions[end].Operand is not Mono.Cecil.FieldReference field||!fields.Contains(field.FullName)) continue;
                    int start=end-1; while(start>=0&&instructions[start].OpCode.Code!=Mono.Cecil.Cil.Code.Newarr) start--;
                    if(start<0) continue;
                    for(int index=start+1;index<end;index++) if(instructions[index].OpCode.Code==Mono.Cecil.Cil.Code.Ldstr) yield return (string)instructions[index].Operand;
                }
            }
        }
        var supportedTags=new HashSet<string>(bsml.MainModule.Types.Where(t=>!t.IsAbstract&&t.Namespace.StartsWith("BeatSaberMarkupLanguage.Tags",StringComparison.Ordinal)).SelectMany(TagAliases),StringComparer.Ordinal);
        Check(supportedTags.Contains("scrollable-container")&&!supportedTags.Contains("scrollable"),"Actual BSML tag registry distinguishes the supported scroll container");
        foreach(var markup in metadata.MainModule.Resources.OfType<Mono.Cecil.EmbeddedResource>().Where(r=>r.Name.EndsWith(".bsml",StringComparison.Ordinal)))
        {
            using var markupReader=new StreamReader(markup.GetResourceStream()); var document=System.Xml.Linq.XDocument.Parse(markupReader.ReadToEnd());
            Check(document.Descendants().All(e=>supportedTags.Contains(e.Name.LocalName)),"Every tag is supported by the installed BSML: "+markup.Name);
            var draftEditor=document.Descendants("string-setting").Single(e=>(string?)e.Attribute("value")=="draft");
            Check((string?)draftEditor.Attribute("apply-on-change")=="true"&&(string?)draftEditor.Attribute("bind-value")=="true",
                "Keyboard confirmation saves the shared draft and draft changes refresh the editor: "+markup.Name);
        }
        Check(!refs.Any(m=>m.Name is "PresentFlowCoordinator" or "CreateFlowCoordinator" or "ProvideInitialViewControllers" or "SetGlobalUserInteraction"),"Management never starts or locks a central flow transition");
        var openMethod=metadata.MainModule.Types.Single(t=>t.Name=="ChatPanel").Methods.Single(m=>m.Name=="OpenManagement");
        var buildInstruction=openMethod.Body.Instructions.First(i=>i.Operand is Mono.Cecil.MethodReference m&&m.Name=="BuildManagementView");
        var switchInstruction=openMethod.Body.Instructions.First(i=>i.Operand is Mono.Cecil.MethodReference m&&m.Name=="Show"&&m.DeclaringType.Name=="LeftPanelNavigation");
        Check(buildInstruction.Offset<switchInstruction.Offset&&openMethod.Body.ExceptionHandlers.Count>0,"Layout is built before any side-screen change and parser errors are contained");
        using var viewSystem=Mono.Cecil.AssemblyDefinition.ReadAssembly(Path.Combine(gameDir,"Beat Saber_Data","Managed","BeatSaber.ViewSystem.dll"));
        var installedFlow=viewSystem.MainModule.Types.Single(t=>t.FullName=="HMUI.FlowCoordinator");
        Check(installedFlow.Fields.Any(f=>f.Name=="_leftScreenViewController")&&installedFlow.Methods.Any(m=>m.Name=="SetLeftScreenViewController"&&m.Parameters.Count==2),"Left-screen adapter matches the installed HMUI API");
        var actions=metadata.MainModule.Types.Single(t=>t.Name=="ChatPanel").Methods.SelectMany(m=>m.CustomAttributes).Where(a=>a.AttributeType.FullName=="BeatSaberMarkupLanguage.Attributes.UIAction").Select(a=>(string)a.ConstructorArguments[0].Value).ToArray();
        Check(layout.Descendants("button").Select(b=>(string?)b.Attribute("on-click")).All(action=>actions.Contains(action)),"Every management UI button binds an existing game-UI action");
    }
    var plugin=Assembly.LoadFrom(Path.GetFullPath(pluginPath));
    Check(!plugin.GetReferencedAssemblies().Any(a=>a.Name is "QRCoder" or "BiliSaber.Core" or "BiliSaber.Companion"),"Packaged plugin has no companion/core/QR DLL dependency");
    Check(plugin.GetManifestResourceNames().Contains("BiliSaber.QRCoder.dll"),"QR library embedded in game plugin");
    var type=plugin.GetType("BiliSaber.Core.DanmakuProtocol",true)!;
    var list=(System.Collections.ICollection)type.GetMethod("Decode")!.Invoke(null,new object[]{v2})!; Check(list.Count==2,"Actual net472 plugin parses zlib packets");
    var encoded=(bool[][])plugin.GetType("BiliSaber.Core.QrEncoder",true)!.GetMethod("Encode")!.Invoke(null,new object[]{"https://passport.bilibili.com/"})!;
    Check(encoded.Length==qrMatrix.Length,"Actual net472 plugin generates QR modules from embedded resource");
}
Console.WriteLine($"{passed} checks passed. No real account was used; no live message was sent.");
}
catch(Exception ex) { Console.Error.WriteLine("FAIL "+ex); Environment.ExitCode=1; }

sealed class FakeApi:HttpMessageHandler
{
    public Func<HttpRequestMessage, Task>? ObserveSend { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        if (request.RequestUri!.AbsolutePath == "/msg/send" && ObserveSend != null)
        {
            await ObserveSend(request);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"code\":0}") };
        }
        string data=request.RequestUri!.AbsolutePath switch {
            "/x/web-interface/nav"=>"{\"isLogin\":true,\"mid\":42,\"uname\":\"测试账号\"}",
            "/room/v1/Room/getRoomInfoOld"=>"{\"roomStatus\":1,\"roomid\":123}",
            "/room/v1/Room/get_info"=>"{\"room_id\":123,\"live_status\":0}",
            _=>throw new Exception("Unexpected HTTP request")
        };
        return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("{\"code\":0,\"data\":"+data+"}",Encoding.UTF8,"application/json")};
    }
}

sealed class QrApi:HttpMessageHandler
{
    private readonly int outcome;
    public QrApi(int outcome) { this.outcome=outcome; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        string data=request.RequestUri!.AbsolutePath switch {
            "/x/passport-login/web/qrcode/generate"=>"{\"qrcode_key\":\"fixture\",\"url\":\"https://passport.bilibili.com/\"}",
            "/x/passport-login/web/qrcode/poll"=>"{\"code\":"+outcome+"}",
            "/x/web-interface/nav"=>"{\"isLogin\":true,\"mid\":42,\"uname\":\"测试账号\"}",
            "/room/v1/Room/getRoomInfoOld"=>"{\"roomStatus\":1,\"roomid\":123}",
            "/room/v1/Room/get_info"=>"{\"room_id\":123,\"live_status\":0}",
            _=>throw new Exception("Unexpected QR fixture request")
        };
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("{\"code\":0,\"data\":"+data+"}",Encoding.UTF8,"application/json")});
    }
}
