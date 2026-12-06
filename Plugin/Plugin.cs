using System.ComponentModel;
using System.Reflection;
using BeatSaberMarkupLanguage;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.Components;
using BeatSaberMarkupLanguage.Components.Settings;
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
        Log.Info("BiliSaber 0.3.7 started.");
    }
    [OnExit] public void Stop() { harmony?.UnpatchSelf(); if(runner!=null) UnityEngine.Object.Destroy(runner); }
}

internal sealed class ChatPanel:MonoBehaviour,INotifyPropertyChanged
{
    private const string GameplayVisibilityKey = "BiliSaber.ShowDuringGameplay";
    private static readonly Vector2 FeedSize = new(96, 49);
    private static readonly Vector2 ReplySize = new(96, 74);
    private readonly CancellationTokenSource lifetime=new();
    private LoginCoordinator account=null!;
    private FloatingScreen? screen;
    private UnityEngine.EventSystems.BaseRaycaster? chatRaycaster;
    private RectTransform? menuPlane;
    private Vector3 standingPoint;
    private Vector3 menuForward = Vector3.forward;
    private PanelPlacement defaultPlacement = new(4.5f, 28f, 2.9f);
    private PanelPlacement? savedPlacement;
    private float panelScale;
    private float placementSaveAt = float.PositiveInfinity;
    private bool syncingPlacement;
    private bool showDuringGameplay;
    private MenuButton? menuButton;
    private ManagementViewController? management;
    private FlowCoordinator? leftOwner;
    private ViewController? previousLeft;
    private bool managementVisible,playing,qrLogged,replyOpen;
    private StateSnapshot state=new();
    private string sendNotice="";
    private string displayedDraft="";
    private Task<SendResult>? sendTask;
    private CancellationTokenSource? songAnnouncement;
    private float nextTick;
    private Texture2D? qrTexture;
    private bool[][]? currentMatrix;
    private string[] shownPresets = Array.Empty<string>();
    private int editingPreset = -1;
    private string presetDraft = "";
    private string presetFeedback = "";
    [UIComponent("chat-root")] private VerticalLayoutGroup chatRoot=null!;
    [UIComponent("feed")] private VerticalLayoutGroup feed=null!;
    [UIComponent("composer")] private VerticalLayoutGroup composer=null!;
    [UIComponent("reply-button")] private Button replyButton=null!;
    [UIComponent("reply-input")] private StringSetting replyInput=null!;
    [UIComponent("reply-list")] private CustomListTableData replyList=null!;
    [UIComponent("no-presets")] private TextMeshProUGUI noPresets=null!;
    private DanmakuRows? chatRows;
    private DanmakuRows? historyRows;
    [UIComponent("chat-rows")] private VerticalLayoutGroup chatRowsLayout=null!;
    [UIComponent("chat-line")] private TextMeshProUGUI chatLine=null!;
    [UIComponent("notice")] private TextMeshProUGUI notice=null!;
    [UIComponent("draft-preview")] private TextMeshProUGUI draftPreview=null!;
    [UIComponent("preset-list")] private CustomListTableData presetList=null!;
    [UIComponent("no-saved-presets")] private TextMeshProUGUI noSavedPresets=null!;
    [UIComponent("history-rows")] private VerticalLayoutGroup historyRowsLayout=null!;
    [UIComponent("history-line")] private TextMeshProUGUI historyLine=null!;
    [UIComponent("management-root")] private VerticalLayoutGroup managementRoot=null!;
    [UIComponent("management-tabs")] private HorizontalLayoutGroup managementTabs=null!;
    [UIComponent("account-actions")] private HorizontalLayoutGroup accountActions=null!;
    [UIComponent("message-actions")] private HorizontalLayoutGroup messageActions=null!;
    [UIComponent("preset-actions")] private HorizontalLayoutGroup presetActions=null!;
    [UIComponent("account-page")] private VerticalLayoutGroup accountPage=null!;
    [UIComponent("messages-page")] private VerticalLayoutGroup messagesPage=null!;
    [UIComponent("presets-page")] private VerticalLayoutGroup presetsPage=null!;
    [UIComponent("placement-page")] private VerticalLayoutGroup placementPage=null!;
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
    private PanelPlacement Placement => savedPlacement ?? defaultPlacement;
    [UIValue("panel-distance")]
    public float PanelDistance
    {
        get => Placement.Distance;
        set => SetPlacement(new PanelPlacement(value, PanelAngle, PanelHeight));
    }
    [UIValue("panel-angle")]
    public float PanelAngle
    {
        get => Placement.Angle;
        set => SetPlacement(new PanelPlacement(PanelDistance, value, PanelHeight));
    }
    [UIValue("panel-height")]
    public float PanelHeight
    {
        get => Placement.Height;
        set => SetPlacement(new PanelPlacement(PanelDistance, PanelAngle, value));
    }
    private void SetPlacement(PanelPlacement placement)
    {
        if (syncingPlacement) return;
        var current = Placement;
        if (Mathf.Approximately(current.Distance, placement.Distance) &&
            Mathf.Approximately(current.Angle, placement.Angle) &&
            Mathf.Approximately(current.Height, placement.Height)) return;

        savedPlacement = placement;
        placement.Store();
        placementSaveAt = Time.unscaledTime + .5f;
        ApplyPanelPlacement();
        RefreshPlacementBindings();
    }
    [UIAction("reset-placement")]
    private void ResetPlacement()
    {
        savedPlacement = null;
        PanelPlacement.Clear();
        placementSaveAt = Time.unscaledTime;
        ApplyPanelPlacement();
        RefreshPlacementBindings();
    }
    private void RefreshPlacementBindings()
    {
        syncingPlacement = true;
        try
        {
            Notify(nameof(PanelDistance));
            Notify(nameof(PanelAngle));
            Notify(nameof(PanelHeight));
        }
        finally { syncingPlacement = false; }
    }
    [UIValue("preset-draft")]
    public string PresetDraft
    {
        get => presetDraft;
        set
        {
            presetDraft = value ?? "";
            Notify(nameof(PresetDraft));
            Notify(nameof(CanSavePreset));
        }
    }
    [UIValue("preset-feedback")] public string PresetFeedback => presetFeedback;
    [UIValue("save-preset-label")] public string SavePresetLabel => editingPreset < 0 ? "添加到列表" : "保存修改";
    [UIValue("can-save-preset")] public bool CanSavePreset => !account.Busy && !string.IsNullOrWhiteSpace(PresetDraft);
    [UIValue("can-delete-preset")] public bool CanDeletePreset => !account.Busy && editingPreset >= 0;
    [UIAction("login")] private void Login() { if(managementVisible&&CanLogin) account.StartQrLogin(); }
    [UIAction("cancel-login")] private void CancelLogin()=>account.CancelLogin();
    [UIAction("logout")] private void Logout() { if(CanLogout) account.Logout(); }
    [UIAction("new-preset")]
    private void NewPreset()
    {
        presetList.TableView.ClearSelection();
        SetPresetEditor(-1, "", "点击“预设内容”输入，再添加到列表");
    }
    [UIAction("edit-preset")]
    private void EditPreset(TableView table, int index)
    {
        if ((uint)index < shownPresets.Length) SetPresetEditor(index, shownPresets[index], "");
    }
    [UIAction("save-preset")]
    private void SavePreset()
    {
        if (!CanSavePreset) return;
        string text = PresetDraft.Trim();
        var updated = shownPresets.ToList();
        if (editingPreset >= 0) updated[editingPreset] = text;
        else updated.Add(text);
        SavePresets(updated, "已保存");
    }
    [UIAction("delete-preset")]
    private void DeletePreset()
    {
        if (!CanDeletePreset) return;
        var updated = shownPresets.ToList();
        updated.RemoveAt(editingPreset);
        SavePresets(updated, "已删除");
    }
    private void SavePresets(List<string> updated, string success)
    {
        if (!account.SaveReplies(updated.ToArray()))
        {
            presetFeedback = "保存失败，请重试";
            Notify(nameof(PresetFeedback));
            return;
        }
        UpdatePresetLists(account.Controller.Snapshot.QuickReplies);
        SetPresetEditor(-1, "", success);
    }
    private void SetPresetEditor(int index, string text, string feedback)
    {
        editingPreset = index;
        presetFeedback = feedback;
        PresetDraft = text;
        Notify(nameof(SavePresetLabel));
        Notify(nameof(CanDeletePreset));
        Notify(nameof(PresetFeedback));
    }
    private void UpdatePresetLists(string[] presets)
    {
        shownPresets = presets;
        PopulatePresetList(presetList, noSavedPresets);
        PopulatePresetList(replyList, noPresets);
    }
    private void PopulatePresetList(CustomListTableData list, TextMeshProUGUI placeholder)
    {
        if (list == null) return;
        list.TableView.ClearSelection();
        list.Data = shownPresets.Select(text => new CustomListTableData.CustomCellInfo(
            Truncate(text.Replace('<', '＜').Replace('\r', ' ').Replace('\n', ' '), 30))).ToList();
        list.gameObject.SetActive(shownPresets.Length > 0);
        placeholder.gameObject.SetActive(shownPresets.Length == 0);
        list.TableView.ReloadData();
    }
    [UIAction("account-page")] private void ShowAccountPage()=>ShowManagementPage(0);
    [UIAction("messages-page")] private void ShowMessagesPage()=>ShowManagementPage(1);
    [UIAction("presets-page")] private void ShowPresetsPage()=>ShowManagementPage(2);
    [UIAction("placement-page")] private void ShowPlacementPage()=>ShowManagementPage(3);
    private void ShowManagementPage(int page)
    {
        if(page!=0&&account.IsQrLoginActive) account.CancelLogin();
        if(accountPage==null) return;
        accountPage.gameObject.SetActive(page==0); messagesPage.gameObject.SetActive(page==1); presetsPage.gameObject.SetActive(page==2);
        placementPage.gameObject.SetActive(page==3);
        RefreshManagementLayout();
    }
    [UIAction("back-to-mods")] private void BackToMods()
    {
        SetManagementVisible(false);
        try { if(leftOwner!=null&&management!=null&&LeftPanelNavigation.Current(leftOwner)==management) LeftPanelNavigation.Show(leftOwner,previousLeft); }
        catch(Exception ex) { Plugin.Log.Error("Could not restore the left Mods screen: "+ex); }
    }
    [UIAction("open-reply")]
    private void OpenReply()
    {
        if (Interactive && ShowPanel)
        {
            replyList.TableView.ClearSelection();
            SetReplyOpen(true);
        }
    }
    [UIAction("close-reply")] private void CloseReply() => SetReplyOpen(false);
    [UIAction("choose-reply")]
    private void ChooseReply(TableView table, int index)
    {
        if (replyOpen && sendTask == null && (uint)index < shownPresets.Length) Draft = shownPresets[index];
        table.ClearSelection();
    }
    private void SetReplyOpen(bool open)
    {
        if (screen == null || replyOpen == open) return;
        if (!open)
        {
            var keyboard = replyInput.ModalKeyboard.ModalView;
            if (keyboard.gameObject.activeInHierarchy) keyboard.Hide(false, null);
        }

        replyOpen = open;
        // Keep the top edge fixed as the reply form opens below it.
        var top = screen.transform.TransformPoint(Vector3.up * (screen.ScreenSize.y * .5f));
        var size = open ? ReplySize : FeedSize;
        screen.ScreenSize = size;
        screen.ScreenPosition = top - screen.transform.TransformVector(Vector3.up * (size.y * .5f));
        screen.Handle.transform.localScale = new Vector3(12, .7f, .7f);
        feed.gameObject.SetActive(!open);
        composer.gameObject.SetActive(open);
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)chatRoot.transform);
    }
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
        syncingPlacement = true;
        try { ParseLayout("BiliSaber.Management.bsml",parent); }
        finally { syncingPlacement = false; }
        PopulatePresetList(presetList, noSavedPresets);
        historyRows = new DanmakuRows(historyRowsLayout, historyLine, 3, 6);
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
        foreach(var group in new HorizontalOrVerticalLayoutGroup[]{managementRoot,managementTabs,accountActions,messageActions,presetActions,accountPage,messagesPage,presetsPage,placementPage})
        {
            group.childControlWidth=true; group.childControlHeight=true;
            group.childForceExpandWidth=true; group.childForceExpandHeight=false;
            group.childAlignment=TextAnchor.UpperCenter;
            var fitter=group.GetComponent<ContentSizeFitter>();
            if(fitter!=null) { fitter.horizontalFit=ContentSizeFitter.FitMode.Unconstrained; fitter.verticalFit=ContentSizeFitter.FitMode.Unconstrained; }
        }
        foreach(var page in new[]{accountPage,messagesPage,presetsPage,placementPage})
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
        savedPlacement = PanelPlacement.Load();
        showDuringGameplay = PlayerPrefs.GetInt(GameplayVisibilityKey, 1) != 0;
        playing = SceneManager.GetSceneByName("GameCore").isLoaded;
        string gameRoot=Path.GetFullPath(Path.Combine(Application.dataPath,".."));
        account=new LoginCoordinator(Path.Combine(gameRoot,"UserData","BiliSaber"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BiliSaber"));
        account.Restore(); SceneManager.sceneLoaded+=SceneLoaded; SceneManager.sceneUnloaded+=SceneUnloaded;
        SongStartPatch.SongStarted += AnnounceSong;
    }
    private async void AnnounceSong(string songName, string levelId)
    {
        songAnnouncement?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        songAnnouncement = request;
        try
        {
            var result = await Task.Run(() => account.Controller.AnnounceSongAsync(songName, levelId, request.Token));
            if (result != null && result.Status != "Confirmed" && !request.IsCancellationRequested)
                Plugin.Log.Warn("BiliSaber 歌曲播报：" + result.Text);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Plugin.Log.Warn("BiliSaber 歌曲播报失败：" + ex.GetType().Name); }
        finally
        {
            if (ReferenceEquals(songAnnouncement, request)) songAnnouncement = null;
        }
    }
    private void SceneLoaded(Scene scene,LoadSceneMode mode)
    {
        if(scene.name=="GameCore") { playing=true; Plugin.Paused=false; SetManagementVisible(false); }
    }
    private void SceneUnloaded(Scene scene)
    {
        if (scene.name != "GameCore") return;
        SetReplyOpen(false);
        playing = false;
        Plugin.Paused = false;
    }
    private void Update()
    {
        if (Time.unscaledTime >= placementSaveAt) FlushPlacement();
        if (replyOpen && (!Interactive || !ShowPanel)) SetReplyOpen(false);
        if (screen != null && screen.gameObject.activeSelf && !ShowPanel) screen.gameObject.SetActive(false);
        if(Time.unscaledTime<nextTick) return; nextTick=Time.unscaledTime+.2f;
        try { Render(); }
        catch(Exception ex) { Plugin.Log.Warn("BiliSaber UI update failed: "+ex.GetType().Name); nextTick=Time.unscaledTime+5; if(screen!=null) screen.gameObject.SetActive(false); }
    }
    private void Render()
    {
        if(sendTask?.IsCompleted==true)
        {
            try
            {
                var result = sendTask.GetAwaiter().GetResult();
                sendNotice = result.Text;
                if (result.Status == "Confirmed" && Draft.Length == 0) SetReplyOpen(false);
            }
            catch(OperationCanceledException) { sendNotice="发送结果未确认，不会自动重发"; }
            catch(Exception ex) { sendNotice="发送结果未确认（"+ex.GetType().Name+"），不会自动重发"; }
            sendTask=null;
        }
        state=account.Controller.Snapshot;
        if (!shownPresets.SequenceEqual(state.QuickReplies))
        {
            UpdatePresetLists(state.QuickReplies);
            if (editingPreset >= 0) SetPresetEditor(-1, "", "");
        }
        if(menuButton==null&&BeatSaberUI.MainTextFont!=null)
        {
            var candidate=new MenuButton("BiliSaber","B站直播弹幕与账号管理",OpenManagement,true);
            MenuButtons.Instance.RegisterButton(candidate); menuButton=candidate; Plugin.Log.Info("Registered BiliSaber in the main-menu Mods list.");
        }
        RefreshDraftBinding();
        foreach(string property in new[]{nameof(AccountInfo),nameof(SetupStatus),nameof(SetupFeedback),nameof(CanLogin),nameof(CanCancelLogin),nameof(CanLogout),nameof(CanSend),nameof(SendFeedback),nameof(CanSavePreset),nameof(CanDeletePreset)}) Notify(property);
        if (historyRowsLayout != null && historyRowsLayout.gameObject.activeInHierarchy)
            historyRows?.Render(state.Messages);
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
        if (!ShowPanel)
        {
            SetReplyOpen(false);
            if (screen != null) screen.gameObject.SetActive(false);
            return;
        }
        if(screen==null)
        {
            if (panelScale <= 0 || BeatSaberUI.MainTextFont == null) return;
            BuildChatScreen(GetPanelPose());
        }
        replyButton.gameObject.SetActive(Interactive);
        screen!.ShowHandle=Interactive;
        if (chatRaycaster != null) chatRaycaster.enabled = Interactive;
        screen.gameObject.SetActive(true);
        if (!replyOpen) chatRows?.Render(state.Messages);
    }
    private void CaptureMenuPanelPose()
    {
        var screens = FindObjectOfType<ScreenSystem>();
        if (screens == null || screens.mainScreen == null) return;
        var plane = (RectTransform)screens.mainScreen.transform;
        Rect rect = plane.rect;
        if (rect.width <= 0 || rect.height <= 0) return;

        var player = FindObjectOfType<MenuPlayerController>();
        Vector3 origin = player != null ? player.transform.position : Vector3.zero;
        Vector3 menuRadial = Vector3.ProjectOnPlane(plane.TransformPoint(rect.center) - origin, Vector3.up);
        float radius = menuRadial.magnitude;
        if (radius < .5f) return;

        float yaw = 28f;
        float top = plane.TransformPoint(new Vector3(rect.center.x, rect.yMax, 0)).y;
        if (screens.rightScreen != null && screens.rightScreen.transform is RectTransform right)
        {
            Vector3 rightRadial = Vector3.ProjectOnPlane(right.TransformPoint(right.rect.center) - origin, Vector3.up);
            float rightYaw = Vector3.SignedAngle(menuRadial, rightRadial, Vector3.up);
            if (rightRadial.magnitude >= .5f && rightYaw > 10f && rightYaw < 85f)
            {
                radius = Mathf.Min(radius, rightRadial.magnitude);
                yaw = Mathf.Clamp(rightYaw - 5f, 24f, 32f);
                top = Mathf.Max(top, right.TransformPoint(new Vector3(right.rect.center.x, right.rect.yMax, 0)).y);
            }
        }

        // Use the inside of the menu arc. Adjust its height with the distance so it
        // stays in the upper-right instead of moving higher in the player's view.
        const float innerArcRatio = .84f;
        radius *= innerArcRatio;
        float eyeLevel = origin.y + 1.65f;
        top = Mathf.Lerp(eyeLevel, top + .06f, innerArcRatio);
        panelScale = plane.TransformVector(Vector3.right * (rect.width * .47f)).magnitude / FeedSize.x;
        standingPoint = origin;
        menuForward = menuRadial.normalized;
        defaultPlacement = new PanelPlacement(radius, yaw, top - origin.y + FeedSize.y * panelScale * .5f);
        menuPlane = plane;
        ApplyPanelPlacement();
        RefreshPlacementBindings();
        Plugin.Log.Debug($"BiliSaber menu arc: radius {Placement.Distance:F2} m, yaw {Placement.Angle:F0}°, height {Placement.Height:F2} m.");
    }
    private Pose GetPanelPose()
    {
        var placement = Placement;
        var outward = Quaternion.AngleAxis(placement.Angle, Vector3.up) * menuForward;
        var center = standingPoint + outward * placement.Distance + Vector3.up * placement.Height;
        return new Pose(center, Quaternion.LookRotation(outward, Vector3.up));
    }
    private void ApplyPanelPlacement()
    {
        if (screen == null) return;
        var pose = GetPanelPose();
        float replyOffset = (screen.ScreenSize.y - FeedSize.y) * panelScale * .5f;
        screen.transform.localScale = Vector3.one * panelScale;
        screen.transform.SetPositionAndRotation(pose.position - Vector3.up * replyOffset, pose.rotation);
    }
    private void StoreDraggedPlacement()
    {
        if (screen == null) return;
        var center = screen.transform.TransformPoint(Vector3.up * ((screen.ScreenSize.y - FeedSize.y) * .5f));
        var offset = center - standingPoint;
        var horizontal = Vector3.ProjectOnPlane(offset, Vector3.up);
        float angle = horizontal.sqrMagnitude > .0001f ? Vector3.SignedAngle(menuForward, horizontal, Vector3.up) : PanelAngle;
        SetPlacement(new PanelPlacement(horizontal.magnitude, angle, offset.y));
        ApplyPanelPlacement();
        FlushPlacement();
    }
    private void FlushPlacement()
    {
        if (float.IsPositiveInfinity(placementSaveAt)) return;
        placementSaveAt = float.PositiveInfinity;
        PlayerPrefs.Save();
    }
    private void BuildChatScreen(Pose pose)
    {
        var candidate = FloatingScreen.CreateFloatingScreen(FeedSize, true, pose.position, pose.rotation, 0, false);
        try
        {
            candidate.transform.localScale = Vector3.one * panelScale;
            candidate.HandleSide = FloatingScreen.Side.Top;
            candidate.Handle.transform.localScale = new Vector3(12, .7f, .7f);
            candidate.HandleReleased += (_, _) => StoreDraggedPlacement();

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
            var root = (RectTransform)chatRoot.transform;
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.offsetMin = root.offsetMax = Vector2.zero;
            foreach (var group in new[] { chatRoot, feed, composer })
            {
                group.childControlWidth = group.childControlHeight = true;
                group.childForceExpandHeight = false;
                group.childForceExpandWidth = group != feed;
                group.childAlignment = TextAnchor.UpperCenter;
            }
            feed.GetComponent<LayoutElement>().flexibleHeight = 1;
            chatRows = new DanmakuRows(chatRowsLayout, chatLine, 6, 5.4f);
            composer.gameObject.SetActive(false);
            PopulatePresetList(replyList, noPresets);
            LayoutRebuilder.ForceRebuildLayoutImmediate(root);

            notice.richText=false; draftPreview.richText=false;
            notice.maxVisibleLines=2; notice.overflowMode=TextOverflowModes.Ellipsis;
            draftPreview.maxVisibleLines=2; draftPreview.overflowMode=TextOverflowModes.Ellipsis;
            chatRaycaster = candidate.GetComponent<UnityEngine.EventSystems.BaseRaycaster>();
            UnityEngine.Object.DontDestroyOnLoad(candidate.gameObject);
            screen = candidate;
            Plugin.Log.Info("Built BiliSaber chat feed and reply form.");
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
        FlushPlacement();
        SongStartPatch.SongStarted -= AnnounceSong;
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
