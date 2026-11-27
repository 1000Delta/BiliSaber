using System.ComponentModel;
using System.Reflection;
using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.FloatingScreen;
using BeatSaberMarkupLanguage.MenuButtons;
using BiliSaber.Core;
using HarmonyLib;
using HMUI;
using IPA;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Logger=IPA.Logging.Logger;
using Screen=UnityEngine.Screen;

namespace BiliSaber;

[Plugin(RuntimeOptions.SingleStartInit)]
public sealed class Plugin
{
    private GameObject? runner;
    private Harmony? harmony;
    internal static Logger Log=null!;
    internal static bool Paused;
    [Init] public Plugin(Logger log) { Log=log; }
    [OnStart] public void Start()
    {
        harmony=new Harmony("me.1000delta.bilisaber"); harmony.PatchAll(typeof(Plugin).Assembly);
        runner=new GameObject("BiliSaber"); UnityEngine.Object.DontDestroyOnLoad(runner); runner.AddComponent<ChatPanel>();
        Log.Info("BiliSaber 0.3.3 started.");
    }
    [OnExit] public void Stop() { harmony?.UnpatchSelf(); if(runner!=null) UnityEngine.Object.Destroy(runner); }
}

internal sealed class ChatPanel:MonoBehaviour,INotifyPropertyChanged
{
    private const string GameplayVisibilityKey = "BiliSaber.ShowDuringGameplay";
    private static readonly Vector2 PanelSize = new(116, 90);
    private readonly CancellationTokenSource lifetime=new();
    private LoginCoordinator account=null!;
    private FloatingScreen? screen;
    private UnityEngine.EventSystems.BaseRaycaster? chatRaycaster;
    private RectTransform? menuPlane;
    private Pose? menuPanelPose;
    private float panelScale;
    private bool showDuringGameplay;
    private MenuButton? menuButton;
    private ManagementViewController? management;
    private FlowCoordinator? leftOwner;
    private ViewController? previousLeft;
    private bool managementVisible,playing,repliesLoaded,qrLogged;
    private StateSnapshot state=new();
    private string sendNotice="";
    private string displayedDraft="";
    private Task<SendResult>? sendTask;
    private float nextTick;
    private Texture2D? qrTexture;
    private bool[][]? currentMatrix;
    private readonly string[] editableReplies={"谢谢大家！","打完这首回复～","下一首继续！"};
    [UIComponent("heading")] private TextMeshProUGUI heading=null!;
    [UIComponent("chat")] private TextMeshProUGUI chat=null!;
    [UIComponent("notice")] private TextMeshProUGUI notice=null!;
    [UIComponent("draft-preview")] private TextMeshProUGUI draftPreview=null!;
    [UIComponent("editor")] private VerticalLayoutGroup editor=null!;
    [UIComponent("management-history")] private TextMeshProUGUI managementHistory=null!;
    [UIComponent("management-root")] private VerticalLayoutGroup managementRoot=null!;
    [UIComponent("management-tabs")] private HorizontalLayoutGroup managementTabs=null!;
    [UIComponent("account-actions")] private HorizontalLayoutGroup accountActions=null!;
    [UIComponent("message-actions")] private HorizontalLayoutGroup messageActions=null!;
    [UIComponent("account-page")] private VerticalLayoutGroup accountPage=null!;
    [UIComponent("messages-page")] private VerticalLayoutGroup messagesPage=null!;
    [UIComponent("presets-page")] private VerticalLayoutGroup presetsPage=null!;
    [UIComponent("current-user-info")] private TextMeshProUGUI currentUserInfo=null!;
    private bool Interactive=>!playing||Plugin.Paused;
    private bool ShowPanel => state.PanelVisible &&
        (playing ? Plugin.Paused || showDuringGameplay : menuPlane != null && menuPlane.gameObject.activeInHierarchy);
    public event PropertyChangedEventHandler? PropertyChanged;
    [UIValue("account-info")] public string AccountInfo=>AccountPresentation.Format(state);
    [UIValue("setup-status")] public string SetupStatus=>state.Notice;
    [UIValue("setup-feedback")] public string SetupFeedback=>account.Message;
    [UIValue("can-login")] public bool CanLogin=>!account.Busy&&sendTask==null&&!state.SignedIn;
    [UIValue("can-cancel-login")] public bool CanCancelLogin=>account.IsQrLoginActive;
    [UIValue("can-logout")] public bool CanLogout=>state.SignedIn&&!account.Busy&&sendTask==null;
    [UIValue("can-send")] public bool CanSend=>Interactive&&state.PanelVisible&&state.Connected&&sendTask==null;
    [UIValue("send-feedback")] public string SendFeedback=>sendNotice;
    [UIValue("draft-preview")] public string DraftPreview=>"草稿："+Truncate(Draft,100);
    [UIValue("draft")]
    public string Draft
    {
        get => account.Controller.Snapshot.Draft;
        set
        {
            account.Controller.SetDraft(value ?? "");
            RefreshDraftBinding();
        }
    }
    [UIValue("show-during-gameplay")]
    public bool ShowDuringGameplay
    {
        get => showDuringGameplay;
        set
        {
            if (showDuringGameplay == value) return;
            showDuringGameplay = value;
            PlayerPrefs.SetInt(GameplayVisibilityKey, value ? 1 : 0);
            PlayerPrefs.Save();
        }
    }
    [UIValue("reply-one")] public string ReplyOne=>state.QuickReplies.ElementAtOrDefault(0)??"";
    [UIValue("reply-two")] public string ReplyTwo=>state.QuickReplies.ElementAtOrDefault(1)??"";
    [UIValue("reply-three")] public string ReplyThree=>state.QuickReplies.ElementAtOrDefault(2)??"";
    [UIValue("preset-one")] public string PresetOne { get=>editableReplies[0]; set=>editableReplies[0]=value??""; }
    [UIValue("preset-two")] public string PresetTwo { get=>editableReplies[1]; set=>editableReplies[1]=value??""; }
    [UIValue("preset-three")] public string PresetThree { get=>editableReplies[2]; set=>editableReplies[2]=value??""; }
    [UIAction("login")] private void Login() { if(managementVisible&&CanLogin) account.StartQrLogin(); }
    [UIAction("cancel-login")] private void CancelLogin()=>account.CancelLogin();
    [UIAction("logout")] private void Logout() { if(CanLogout) account.Logout(); }
    [UIAction("save-replies")] private void SaveReplies()=>account.SaveReplies(editableReplies.ToArray());
    [UIAction("account-page")] private void ShowAccountPage()=>ShowManagementPage(0);
    [UIAction("messages-page")] private void ShowMessagesPage()=>ShowManagementPage(1);
    [UIAction("presets-page")] private void ShowPresetsPage()=>ShowManagementPage(2);
    private void ShowManagementPage(int page)
    {
        if(page!=0&&account.IsQrLoginActive) account.CancelLogin();
        if(accountPage==null) return;
        accountPage.gameObject.SetActive(page==0); messagesPage.gameObject.SetActive(page==1); presetsPage.gameObject.SetActive(page==2);
        RefreshManagementLayout();
    }
    [UIAction("back-to-mods")] private void BackToMods()
    {
        SetManagementVisible(false);
        try { if(leftOwner!=null&&management!=null&&LeftPanelNavigation.Current(leftOwner)==management) LeftPanelNavigation.Show(leftOwner,previousLeft); }
        catch(Exception ex) { Plugin.Log.Error("Could not restore the left Mods screen: "+ex); }
    }
    [UIAction("reply-one")] private void Reply1()=>SelectReply(0);
    [UIAction("reply-two")] private void Reply2()=>SelectReply(1);
    [UIAction("reply-three")] private void Reply3()=>SelectReply(2);
    private void SelectReply(int index) { if(sendTask==null) Draft=state.QuickReplies.ElementAtOrDefault(index)??""; }
    [UIAction("clear")] private void Clear() { if(sendTask==null) Draft=""; }
    [UIAction("paste")] private void Paste() { if(sendTask==null) Draft=GUIUtility.systemCopyBuffer??""; }
    [UIAction("send")] private void Send()
    {
        if(!CanSend) return;
        string text=Draft; if(string.IsNullOrWhiteSpace(text)) { sendNotice="请先选择快捷回复或输入草稿"; return; }
        var request=new SendRequest{RequestId=Guid.NewGuid().ToString(),Text=text};
        sendNotice="发送中，等待弹幕广播确认…"; sendTask=Task.Run(()=>account.Controller.SendAsync(request,lifetime.Token));
    }
    private void Notify(string property)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(property));
    private void RefreshDraftBinding()
    {
        string draft = Draft;
        if (draft == displayedDraft) return;
        displayedDraft = draft;
        Notify(nameof(Draft));
        Notify(nameof(DraftPreview));
    }
    private void OpenManagement()
    {
        if(managementVisible) return;
        ManagementViewController? candidate=null;
        try
        {
            var owner=BeatSaberUI.MainFlowCoordinator.YoungestChildFlowCoordinatorOrSelf();
            if(owner.isInTransition) return;
            if(management==null)
            {
                candidate=BeatSaberUI.CreateViewController<ManagementViewController>(); candidate.Owner=this;
                // Build before touching any screen. A parser error leaves the original menu intact.
                BuildManagementView(candidate.gameObject); management=candidate; candidate=null;
            }
            leftOwner=owner; previousLeft=LeftPanelNavigation.Current(owner);
            LeftPanelNavigation.Show(owner,management);
            Plugin.Log.Info("Opened BiliSaber on the left screen; center navigation unchanged.");
        }
        catch(Exception ex)
        {
            if(candidate!=null) UnityEngine.Object.Destroy(candidate.gameObject);
            SetManagementVisible(false); Plugin.Log.Error("BiliSaber left page failed to open; preserving the main menu: "+ex);
        }
    }
    internal void BuildManagementView(GameObject parent)
    {
        ParseLayout("BiliSaber.Management.bsml",parent);
        managementHistory.richText=false; managementHistory.enableWordWrapping=true;
        managementHistory.maxVisibleLines=6; managementHistory.overflowMode=TextOverflowModes.Ellipsis;
        currentUserInfo.richText=false; currentUserInfo.enableWordWrapping=true;
        currentUserInfo.maxVisibleLines=4; currentUserInfo.overflowMode=TextOverflowModes.Ellipsis;
        ShowManagementPage(0);
        Plugin.Log.Info("Built BiliSaber left-screen management UI.");
    }
    internal void RefreshManagementLayout()
    {
        if(managementRoot==null) return;
        var root=(RectTransform)managementRoot.transform;
        root.anchorMin=Vector2.zero; root.anchorMax=Vector2.one;
        root.offsetMin=new Vector2(3,3); root.offsetMax=new Vector2(-3,-3);
        foreach(var group in new HorizontalOrVerticalLayoutGroup[]{managementRoot,managementTabs,accountActions,messageActions,accountPage,messagesPage,presetsPage})
        {
            group.childControlWidth=true; group.childControlHeight=true;
            group.childForceExpandWidth=true; group.childForceExpandHeight=false;
            group.childAlignment=TextAnchor.UpperCenter;
            var fitter=group.GetComponent<ContentSizeFitter>();
            if(fitter!=null) { fitter.horizontalFit=ContentSizeFitter.FitMode.Unconstrained; fitter.verticalFit=ContentSizeFitter.FitMode.Unconstrained; }
        }
        foreach(var page in new[]{accountPage,messagesPage,presetsPage})
        {
            var element=page.GetComponent<LayoutElement>(); element.minHeight=0; element.preferredHeight=-1; element.flexibleHeight=1;
        }
        LayoutRebuilder.ForceRebuildLayoutImmediate(root);
    }
    internal void SetManagementVisible(bool visible)
    {
        managementVisible=visible;
        if(visible) RefreshManagementLayout();
        if(!visible&&account.IsQrLoginActive) account.CancelLogin();
    }
    private void ParseLayout(string resource,GameObject parent)
    {
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        using var reader=new StreamReader(stream!); BSMLParser.Instance.Parse(reader.ReadToEnd(),parent,this);
    }
    private void Awake()
    {
        showDuringGameplay = PlayerPrefs.GetInt(GameplayVisibilityKey, 1) != 0;
        playing = SceneManager.GetSceneByName("GameCore").isLoaded;
        string gameRoot=Path.GetFullPath(Path.Combine(Application.dataPath,".."));
        account=new LoginCoordinator(Path.Combine(gameRoot,"UserData","BiliSaber"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BiliSaber"));
        account.Restore(); SceneManager.sceneLoaded+=SceneLoaded; SceneManager.sceneUnloaded+=SceneUnloaded;
    }
    private void SceneLoaded(Scene scene,LoadSceneMode mode)
    {
        if(scene.name=="GameCore") { playing=true; Plugin.Paused=false; SetManagementVisible(false); }
    }
    private void SceneUnloaded(Scene scene) { if(scene.name=="GameCore") { playing=false; Plugin.Paused=false; } }
    private void Update()
    {
        if (screen != null && screen.gameObject.activeSelf && !ShowPanel) screen.gameObject.SetActive(false);
        if(Time.unscaledTime<nextTick) return; nextTick=Time.unscaledTime+.2f;
        try { Render(); }
        catch(Exception ex) { Plugin.Log.Warn("BiliSaber UI update failed: "+ex.GetType().Name); nextTick=Time.unscaledTime+5; if(screen!=null) screen.gameObject.SetActive(false); }
    }
    private void Render()
    {
        if(sendTask?.IsCompleted==true)
        {
            try { sendNotice=sendTask.GetAwaiter().GetResult().Text; }
            catch(OperationCanceledException) { sendNotice="发送结果未确认，不会自动重发"; }
            catch(Exception ex) { sendNotice="发送结果未确认（"+ex.GetType().Name+"），不会自动重发"; }
            sendTask=null;
        }
        state=account.Controller.Snapshot;
        if(!repliesLoaded&&!account.Busy) { for(int i=0;i<3;i++) editableReplies[i]=state.QuickReplies.ElementAtOrDefault(i)??""; repliesLoaded=true; }
        if(menuButton==null&&BeatSaberUI.MainTextFont!=null)
        {
            var candidate=new MenuButton("BiliSaber","B站直播弹幕与账号管理",OpenManagement,true);
            MenuButtons.Instance.RegisterButton(candidate); menuButton=candidate; Plugin.Log.Info("Registered BiliSaber in the main-menu Mods list.");
        }
        RefreshDraftBinding();
        foreach(string property in new[]{nameof(AccountInfo),nameof(SetupStatus),nameof(SetupFeedback),nameof(CanLogin),nameof(CanCancelLogin),nameof(CanLogout),nameof(CanSend),nameof(SendFeedback),nameof(ReplyOne),nameof(ReplyTwo),nameof(ReplyThree),nameof(PresetOne),nameof(PresetTwo),nameof(PresetThree)}) Notify(property);
        if(managementHistory!=null) managementHistory.text=string.Join("\n",state.Messages.Skip(Math.Max(0,state.Messages.Count-3)).Select(m=>Truncate(m.SenderName,10)+"："+Truncate(m.Text,30)));
        var matrix=account.Matrix;
        if(!ReferenceEquals(matrix,currentMatrix))
        {
            if(qrTexture!=null) UnityEngine.Object.Destroy(qrTexture); qrTexture=null; currentMatrix=matrix; qrLogged=false;
            if(matrix!=null)
            {
                int n=matrix.Length; qrTexture=new Texture2D(n,n,TextureFormat.RGBA32,false){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
                var pixels=new Color32[n*n];
                for(int y=0;y<n;y++) for(int x=0;x<n;x++) pixels[(n-y-1)*n+x]=matrix[y][x]?new Color32(0,0,0,255):new Color32(255,255,255,255);
                qrTexture.SetPixels32(pixels); qrTexture.Apply(false,true);
            }
        }
        if (!playing && menuPlane == null) CaptureMenuPanelPose();
        if (!ShowPanel) { if (screen != null) screen.gameObject.SetActive(false); return; }
        if(screen==null)
        {
            if (menuPanelPose is not Pose pose || BeatSaberUI.MainTextFont == null) return;
            BuildChatScreen(pose);
        }
        editor.gameObject.SetActive(Interactive);
        screen!.ShowHandle=Interactive;
        if (chatRaycaster != null) chatRaycaster.enabled = Interactive;
        screen.gameObject.SetActive(true);
        heading.text="BiliSaber · "+state.RoomId;
        chat.text=string.Join("\n",state.Messages.Skip(Math.Max(0,state.Messages.Count-6)).Select(m=>Truncate(m.SenderName,12)+"："+Truncate(m.Text,32)));
        notice.text=Truncate(sendNotice.Length>0?sendNotice:state.Notice,80);
        draftPreview.text=DraftPreview;
    }
    private void CaptureMenuPanelPose()
    {
        var screens = FindObjectOfType<ScreenSystem>();
        if (screens == null || screens.mainScreen == null) return;
        var plane = (RectTransform)screens.mainScreen.transform;
        Rect rect = plane.rect;
        if (rect.width <= 0 || rect.height <= 0) return;

        // Leave the song list and side screens below the chat, on the same depth plane.
        float width = rect.width * .44f;
        float height = width * PanelSize.y / PanelSize.x;
        var center = new Vector3(rect.xMax + width * .5f + rect.width * .025f,
                                 rect.yMax + height * .5f + rect.height * .025f, 0);
        menuPanelPose = new Pose(plane.TransformPoint(center), plane.rotation);
        panelScale = plane.TransformVector(Vector3.right * width).magnitude / PanelSize.x;
        menuPlane = plane;
    }
    private void BuildChatScreen(Pose pose)
    {
        var candidate = FloatingScreen.CreateFloatingScreen(PanelSize, true, pose.position, pose.rotation, 0, false);
        try
        {
            candidate.transform.localScale = Vector3.one * panelScale;
            candidate.HandleSide = FloatingScreen.Side.Top;
            candidate.Handle.transform.localScale = new Vector3(12, .7f, .7f);

            var backdrop = new GameObject("BiliSaber Chat Background", typeof(RectTransform), typeof(Image));
            backdrop.layer = candidate.gameObject.layer;
            var rect = (RectTransform)backdrop.transform;
            rect.SetParent(candidate.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var tint = backdrop.GetComponent<Image>();
            tint.color = new Color(.025f, .04f, .07f, .20f);
            tint.raycastTarget = false;

            ParseLayout("BiliSaber.Panel.bsml", candidate.gameObject);
            heading.richText=false; chat.richText=false; notice.richText=false; draftPreview.richText=false;
            chat.enableWordWrapping=true; chat.maxVisibleLines=8; chat.overflowMode=TextOverflowModes.Ellipsis;
            notice.maxVisibleLines=2; notice.overflowMode=TextOverflowModes.Ellipsis;
            draftPreview.maxVisibleLines=2; draftPreview.overflowMode=TextOverflowModes.Ellipsis;
            chatRaycaster = candidate.GetComponent<UnityEngine.EventSystems.BaseRaycaster>();
            UnityEngine.Object.DontDestroyOnLoad(candidate.gameObject);
            screen = candidate;
        }
        catch
        {
            UnityEngine.Object.Destroy(candidate.gameObject);
            throw;
        }
    }
    private void OnGUI()
    {
        if(account==null||Event.current.type!=EventType.Repaint||qrTexture==null||Screen.width<100||Screen.height<100) return;
        if(!MirrorQrVisibility.ShouldShow(account.IsQrLoginActive,true,account.Controller.Snapshot.SignedIn,managementVisible,Interactive)) return;
        int available=Math.Min(Screen.width-48,Screen.height-48);
        int side=qrTexture.width*Math.Max(1,Math.Min(6,available/qrTexture.width));
        var rect=new Rect((Screen.width-side)/2f,(Screen.height-side)/2f,side,side);
        GUI.DrawTexture(new Rect(rect.x-8,rect.y-8,side+16,side+16),Texture2D.whiteTexture,ScaleMode.StretchToFill,false);
        GUI.DrawTexture(rect,qrTexture,ScaleMode.ScaleToFit,false);
        if(!qrLogged) { qrLogged=true; Plugin.Log.Info("Rendered temporary login QR in the mirror (display only)."); }
    }
    private static string Truncate(string text,int length)=>text.Length<=length?text:text.Substring(0,length)+"…";
    private async void OnDestroy()
    {
        SceneManager.sceneLoaded-=SceneLoaded; SceneManager.sceneUnloaded-=SceneUnloaded; lifetime.Cancel(); SetManagementVisible(false);
        if(menuButton!=null) MenuButtons.Instance.UnregisterButton(menuButton);
        if(management!=null) UnityEngine.Object.Destroy(management.gameObject);
        if(screen!=null) UnityEngine.Object.Destroy(screen.gameObject); if(qrTexture!=null) UnityEngine.Object.Destroy(qrTexture);
        try { await account.DisposeAsync(); } catch(Exception ex) { Plugin.Log.Warn("BiliSaber shutdown: "+ex.GetType().Name); }
        lifetime.Dispose();
    }
}

[HarmonyPatch(typeof(GamePause),nameof(GamePause.Pause))]
internal static class PausePatch { private static void Postfix()=>Plugin.Paused=true; }
[HarmonyPatch(typeof(GamePause),nameof(GamePause.Resume))]
internal static class ResumePatch { private static void Postfix()=>Plugin.Paused=false; }
