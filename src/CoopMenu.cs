extern alias Game;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using BepInEx;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppInterop.Runtime.Attributes;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using CharacterPage=Game::Wilson.UI.WSCharacterSelectPage;
using CharacterItemUI=Game::Wilson.UI.WSCharacterItem;
using WSSiloSelectionPage = Game::Wilson.UI.WSSiloSelectionPage;
using WSSiloSelectionListItem = Game::VampireSurvivors.WSSiloSelectionListItem;
using Object = UnityEngine.Object;

namespace WarhammerCoop;

public sealed class CoopMenu : MonoBehaviour
{
    private readonly ConcurrentQueue<string> _events = new();
    private readonly ConcurrentQueue<(int Session,string Folder)> _campaigns = new();
    private int _sessionGeneration;
    private string? _pendingCampaign;
    private WSSiloSelectionPage? _page;
    private WSSiloSelectionListItem? _last;
    private RectTransform? _card;
    private GameObject? _overlay;
    private TextMeshProUGUI? _status;
    private string _lastStatus="Создайте игру или введите код хоста.";
    
    private TMP_InputField? _address;
    private string _shownLobbyCode="";
    private bool _editingAddress,_selectAddress;
    private int _addressCaret;
    private TextMeshProUGUI? _caretLabel;
    private Button? _template;
    private int _guestHero;
    private Button? _startRun;
    private TMP_FontAsset? _font;
    private TMP_FontAsset? _titleFont;
    private Texture2D? _bannerTexture;
    private Sprite? _bannerSprite;
    private LanLobby? _lan;
    private SteamLobby? _steam;
    private CombatChannel? _combat;
    private bool _useSteam = true;
    private float _nextSearch;
    private bool _reportedError;
    private bool _launchSession;

    public CoopMenu(IntPtr ptr) : base(ptr) { }

    public void Update()
    {
        try
        {
            UpdateRunPick();
            if (Time.unscaledTime >= _nextSearch && GameplayRuntime.Instance?.InBattleView!=true)
            {
                _nextSearch = Time.unscaledTime + 1;
                FindPage();
            }
            if (_card != null && _last != null && _page != null && _page.isActiveAndEnabled) PositionCard();
            if(_combat?.ReturnToLobby==true&&_combat.PickRound==0&&!_returnFromPicker&&_page!=null&&_page.gameObject.activeInHierarchy){_combat.ReturnToLobby=false;Open();}
            if(_overlay!=null&&_overlay.activeSelf)RefreshLobby();
            if (_steam != null)
            {
                try { _steam.Tick(); }
                catch (Exception e) { Disconnect();SetStatus(e.Message); }
            }
            while (_events.TryDequeue(out string? message)) SetStatus(message);
            while(_campaigns.TryDequeue(out var snapshot))
                if(snapshot.Session==_sessionGeneration)_pendingCampaign=snapshot.Folder;
            if(_pendingCampaign!=null&&_combat?.PickRound==0&&!_returnFromPicker&&GameplayRuntime.Instance?.RemoteRunActive!=true)
            {
                string folder=_pendingCampaign;_pendingCampaign=null;
                SaveIsolation.ActivateReplica(folder);
                SetStatus("Кампания хоста загружена. Общий прогресс записывает хост.");
            }
            if (_overlay != null && _overlay.activeSelf && Input.GetKeyDown(KeyCode.Escape)) _overlay.SetActive(false);
            if(_overlay!=null&&_overlay.activeSelf)
            {
                if(Input.GetMouseButtonDown(0)&&_address!=null&&_combat==null)
                {
                    var canvas=_overlay.GetComponentInParent<Canvas>();
                    _editingAddress=RectTransformUtility.RectangleContainsScreenPoint(_address.GetComponent<RectTransform>(),Input.mousePosition,canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera);
                    if(_editingAddress)_addressCaret=_address.text.Length;
                }
                if(_address!=null)
                {
                    _address.textComponent.text=_address.text;
                    _address.placeholder.gameObject.SetActive(_address.text.Length==0);
                    _caretLabel!.gameObject.SetActive(_editingAddress&&Time.unscaledTime%1<.6f);
                    _addressCaret=Math.Min(_addressCaret,_address.text.Length);
                    float width=_address.textComponent.GetPreferredValues(_address.text.Substring(0,_addressCaret)).x;
                    _caretLabel.rectTransform.anchoredPosition=new Vector2(Math.Min(width,_address.textViewport.rect.width),0);
                }
            }
        }
        catch (Exception e)
        {
            if (!_reportedError) { _reportedError = true; Plugin.Logger.LogError(e); }
        }
    }

    private void FindPage()
    {
        foreach (var page in Resources.FindObjectsOfTypeAll<WSSiloSelectionPage>())
        {
            if (page == null || !page.gameObject.activeInHierarchy) continue;
            if (_page != null && _page.Pointer == page.Pointer && _card != null) return;
            var cards = page.GetComponentsInChildren<WSSiloSelectionListItem>(false)
                .OrderByDescending(c => c.transform.position.y).ToArray();
            if (cards.Length < 2) continue;
            _page = page; _last = cards.Last();
            _template = page.startButton.GetActiveItem();
            _font = _template.GetComponentInChildren<TextMeshProUGUI>(true).font;
            if(Environment.GetCommandLineArgs().Contains("--wh-coop-diagnostics"))DumpTree(page.transform);
            AddCard();
            if (!_launchSession)
            {
                _launchSession=true;
                var args=Environment.GetCommandLineArgs();
                if(args.Contains("--wh-coop-host")){_useSteam=false;Host();}
                int join=Array.IndexOf(args,"--wh-coop-join");
                if(join>=0&&join+1<args.Length){Open();_useSteam=false;_address!.text=args[join+1];Join();_overlay!.SetActive(false);}
            }
            Plugin.Logger.LogInfo("Native Co-op card added below the two world cards.");
            return;
        }
    }

    private void AddCard()
    {
        _bannerTexture = BannerLoader.Load();
        _bannerSprite = Sprite.Create(_bannerTexture,new Rect(0,0,_bannerTexture.width,_bannerTexture.height),new Vector2(.5f,.5f));
        var clone = Object.Instantiate(_last!.gameObject, _page!.transform);
        clone.name = "WarhammerCoop-Card";
        foreach (var script in clone.GetComponentsInChildren<MonoBehaviour>(true))
            if (script.TryCast<Graphic>() == null && script.TryCast<Mask>() == null && script.TryCast<RectMask2D>() == null) script.enabled = false;
        var oldSelectable = clone.GetComponent<WSSiloSelectionListItem>();
        var background = oldSelectable._SiloBackgroundImage;
        var label = oldSelectable._SiloLabelText;
        var colors = oldSelectable.colors;
        var target = oldSelectable.targetGraphic;
        var transition = oldSelectable.transition;
        var sprites = oldSelectable.spriteState;
        _titleFont = label.font;
        Object.DestroyImmediate(oldSelectable);
        if (background != null)
        {
            background.sprite = _bannerSprite;
            background.color = Color.white;
            background.preserveAspect = false;
            Stretch(background.rectTransform);
        }
        // Keep the game's own font asset, size, material, outline and normal color.
        label.text = "Co-op";
        var button = clone.AddComponent<Button>();
        button.targetGraphic = target; button.colors = colors;
        button.transition = transition; button.spriteState = sprites;
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener((UnityAction)(() => Open()));
        var layout = clone.GetComponent<LayoutElement>();
        if (layout != null) layout.ignoreLayout = true;
        _card = clone.GetComponent<RectTransform>();
        PositionCard();
        clone.SetActive(true);
    }

    private void PositionCard()
    {
        var corners = new Il2CppStructArray<Vector3>(4);
        _last!.GetComponent<RectTransform>().GetWorldCorners(corners);
        Vector3 lo = _page!.transform.InverseTransformPoint(corners[0]);
        Vector3 hi = _page.transform.InverseTransformPoint(corners[2]);
        float height = hi.y - lo.y;
        _card!.anchorMin = _card.anchorMax = new Vector2(.5f, .5f);
        _card.pivot = new Vector2(.5f, .5f);
        _card.localScale = Vector3.one;
        _card.sizeDelta = new Vector2(hi.x - lo.x, height);
        _card.anchoredPosition = new Vector2((lo.x + hi.x) / 2, lo.y - height * .075f - height / 2);
    }

    private string _menuLanguage="";
    private void Open()
    {
        if (_overlay != null && _menuLanguage!=CoopLanguage.Code){Object.Destroy(_overlay);_overlay=null;}
        if (_overlay == null){BuildPanel();_menuLanguage=CoopLanguage.Code;}
        RefreshTransportHint();
        _overlay!.SetActive(true);
        _overlay.transform.SetAsLastSibling();
    }

    private static Image Surface(Transform parent,string name,float x,float y,float width,float height,Color color)
    {
        var rect=MakeRect(name,parent);Place(rect,x,y,width,height);
        var image=rect.gameObject.AddComponent<Image>();image.color=color;image.raycastTarget=false;return image;
    }
    private static readonly Color Brass=new(.70f,.54f,.28f);
    private static readonly Color Slate=new(.16f,.16f,.16f);
    private Button FlatButton(Transform parent,string key,float x,float y,float w,float h,Action action)
    {
        var face=Surface(parent,"CoopButton-"+key,x,y,w,h,Slate);face.raycastTarget=true;
        var b=face.gameObject.AddComponent<Button>();b.targetGraphic=face;
        var colors=b.colors;colors.highlightedColor=new Color(1.35f,1.3f,1.15f);colors.pressedColor=new Color(.8f,.75f,.6f);b.colors=colors;
        b.onClick.AddListener((UnityAction)(()=>action()));
        var caption=Text("Caption",face.transform,key,18,new Color(.93f,.87f,.73f));Stretch(caption.rectTransform,4);
        caption.alignment=TextAlignmentOptions.Center;caption.enableAutoSizing=true;caption.fontSizeMax=18;caption.fontSizeMin=12;
        return b;
    }
    private void BuildPanel()
    {
        _overlay=MakeRect("WarhammerCoop-Lobby",_page!.transform).gameObject;
        Stretch(_overlay.GetComponent<RectTransform>());
        _overlay.AddComponent<Image>().color=new Color(0,0,0,.78f);
        var frame=Surface(_overlay.transform,"Frame",0,0,752,538,Brass);
        var body=Surface(frame.transform,"Panel",0,0,748,534,new Color(.09f,.09f,.10f)).rectTransform;
        body.gameObject.GetComponent<Image>().raycastTarget=true;
        var header=Surface(body,"Header",0,208,748,118,new Color(.10f,.085f,.13f));
        var art=MakeRect("Banner",header.transform);Place(art,153,0,442,118);
        var image=art.gameObject.AddComponent<RawImage>();image.texture=_bannerTexture;image.uvRect=new Rect(0,.08f,1,.84f);image.raycastTarget=false;
        var title=Text("Title",header.transform,"Co-op",43,new Color(1,.89f,.62f));title.font=_titleFont;
        Place(title.rectTransform,-224,0,240,64);title.alignment=TextAlignmentOptions.MidlineLeft;
        Surface(body,"HeaderRule",0,148,748,2,Brass);
        _steamTab=FlatButton(body,"STEAM",-178,112,344,43,()=>SelectTransport(true));
        _lanTab=FlatButton(body,"ЛОКАЛЬНАЯ СЕТЬ",178,112,344,43,()=>SelectTransport(false));
        _tabRule=Surface(body,"SelectedTransport",-178,90,344,3,Brass).rectTransform;
        _idle=MakeRect("Setup",body);Stretch(_idle);
        var left=Surface(_idle,"Host",-191,-17,318,174,new Color(.15f,.135f,.11f));
        var right=Surface(_idle,"Join",164,-17,372,174,new Color(.12f,.13f,.14f));
        var heading=TextAt(left.transform,"Своя игра",0,52,288,48,21);
        heading.color=new Color(.99f,.87f,.65f);
        MakeButton(left.transform,"СОЗДАТЬ ИГРУ",0,-59,282,50,Host);
        var hint=TextAt(right.transform,"Игра друга",0,66,340,26,17);
        hint.alignment=TextAlignmentOptions.MidlineLeft;
        _address=InputBox(right.transform);
        Place(_address.GetComponent<RectTransform>(),-50,28,241,40);
        FlatButton(right.transform,"ВСТАВИТЬ",124,28,92,40,PasteAddress);

        MakeButton(right.transform,"ПОДКЛЮЧИТЬСЯ",0,-59,344,46,Join);
        _session=MakeRect("Session",body);Stretch(_session);
        Surface(_session,"SessionPanel",0,-18,700,174,new Color(.14f,.135f,.12f));
        _sessionLabel=TextAt(_session,"Код игры",-74,45,474,32,18);
        _sessionLabel.alignment=TextAlignmentOptions.MidlineLeft;
        _sessionCode=TextAt(_session,"",-74,-3,474,52,27);
        _sessionCode.alignment=TextAlignmentOptions.MidlineLeft;
        _copy=FlatButton(_session,"КОПИРОВАТЬ",241,-2,160,40,CopyAddress);
        _startRun=MakeButton(_session,"НАЧАТЬ",0,-72,314,48,StartRun);
        _status=TextAt(body,_lastStatus,0,-141,680,64,18);
        _status.enableAutoSizing=true;_status.fontSizeMax=18;_status.fontSizeMin=14;
        Surface(body,"FooterRule",0,-189,700,1,Brass);
        _leave=FlatButton(body,"ОТКЛЮЧИТЬСЯ",250,-225,200,40,Disconnect);
        FlatButton(body,"НАЗАД",-268,-225,164,40,()=>_overlay.SetActive(false));
        _layoutState=null;RefreshLobby();
    }
    private RectTransform? _idle,_session,_tabRule;
    private Button? _steamTab,_lanTab,_leave,_copy;
    private TextMeshProUGUI? _sessionCode,_sessionLabel;
    private string _lanAddress="",_joinedAddress="";
    private (bool,bool,bool,bool,string,string)? _layoutState;
    private void RefreshLobby()
    {
        if(_idle==null)return;
        bool active=_combat!=null,host=_combat?.IsHost==true;
        string code=active?(host?(_useSteam?_steam?.Code??"":_lanAddress):_joinedAddress):"";
        bool ready=host&&((_steam?.Code.Length??0)>0||(_lan?.BoundPort??0)>0);
        var state=(_useSteam,active,host,ready,code,_lastStatus);
        if(_layoutState==state)return;
        _layoutState=state;
        _idle.gameObject.SetActive(!active);_session!.gameObject.SetActive(active);
        _leave!.gameObject.SetActive(active);
        _steamTab!.interactable=!active||_useSteam;_lanTab!.interactable=!active||!_useSteam;
        _tabRule!.anchoredPosition=new Vector2(_useSteam?-178:178,90);
        _startRun!.gameObject.SetActive(host);
        _startRun.interactable=ready;

        _sessionLabel!.text=CoopLanguage.Menu(_useSteam?"Код игры":"IP-адрес");
        _sessionCode!.text=code;
        _copy!.gameObject.SetActive(active&&code.Length>0);
        bool showStatus=_lastStatus!="Создайте игру или введите код хоста."&&_lastStatus!="Создайте игру или подключитесь к хосту.";
        _status!.gameObject.SetActive(showStatus);
    }
    private static CoopMenu? _instance;
    private Game::Wilson.UI.WSStageSelectPage? _pendingStage;
    private bool _passingStage;
    private readonly System.Collections.Generic.Dictionary<int,long> _offeredSlots=new();
    private GameObject? _pickCanvas;
    private long _shownRound,_submittedRound,_queuedChoiceRound;
    
    private int _selectedPick;
    private string _lastPickStatus="";
    internal static void InstallRunPicker()
    {
        new HarmonyLib.Harmony("local.warhammercoop.nativeheropicker").Patch(HarmonyLib.AccessTools.Method(typeof(CharacterPage),"ConfirmCharacter"),prefix:new HarmonyLib.HarmonyMethod(typeof(CoopMenu),nameof(BeforeCharacter)));
        new HarmonyLib.Harmony("local.warhammercoop.pickerpurchase").Patch(HarmonyLib.AccessTools.Method(typeof(CharacterPage),"BuyCharacter"),prefix:new HarmonyLib.HarmonyMethod(typeof(CoopMenu),nameof(AllowPurchase)));
        new HarmonyLib.Harmony("local.warhammercoop.quickpick").Patch(HarmonyLib.AccessTools.Method(typeof(Game::Wilson.UI.WSMainMenuPage),"QuickStartGame"),prefix:new HarmonyLib.HarmonyMethod(typeof(CoopMenu),nameof(BeforeQuickStart)));
        var prefix=typeof(CoopMenu).GetMethod(nameof(BeforeStage),BindingFlags.NonPublic|BindingFlags.Static);
        new HarmonyLib.Harmony("local.warhammercoop.runpicker").Patch(HarmonyLib.AccessTools.Method(typeof(Game::Wilson.UI.WSStageSelectPage),"ConfirmStage"),prefix:new HarmonyLib.HarmonyMethod(prefix));
    }
    private static bool BeforeQuickStart(Game::Wilson.UI.WSMainMenuPage __instance)
    {
        var c=_instance?._combat;
        if(c==null||!c.IsHost||c.Peers.Length==0)return true;
        var start=__instance._StartButtons.GetActiveItem();if(start!=null&&start.IsInteractable())start.onClick.Invoke();
        return false;
    }
    private static bool AllowPurchase()=>_instance?._returnFromPicker!=true;
    private static bool BeforeCharacter(CharacterPage __instance)
    {
        var menu=_instance;var c=menu?._combat;
        if(menu==null||c==null)return true;
        if(c.IsHost){
            var nativeItems=__instance.GetComponentsInChildren<CharacterItemUI>(false).Where(item=>item.CharacterItem!=null).ToArray();
            c.PickRoster=nativeItems.Where(item=>item.IsCharAvailable()).Select(item=>(int)item.CharacterItem.CharacterType).Distinct().ToArray();
            c.Catalog=nativeItems
                .Select(item=>(int)item.CharacterItem.CharacterType).Where(id=>id>=5000&&id<5200).Distinct().ToArray();
            return true;
        }
        if(!menu._returnFromPicker)return true;
        int id=(int)__instance._currentType;
        if(c.PickRound!=0&&Array.IndexOf(c.PickRoster,id)>=0&&menu._submittedRound!=c.PickRound){
            menu._selectedPick=id;menu.ConfirmRunHero();
        }
        return false;
    }
    private float _nextPickNavigation;
    private IntPtr _navigatingPage;
    private float _navigationAt;
    private bool NavigateOnce(MonoBehaviour page){
        if(page.Pointer==_navigatingPage&&Time.unscaledTime-_navigationAt<3)return false;
        _navigatingPage=page.Pointer;_navigationAt=Time.unscaledTime;return true;
    }
    private long _configuredRound;
    private CharacterPage? _configuredPage;
    private bool _returnFromPicker;
    private readonly System.Collections.Generic.List<GameObject> _hiddenPickGraphics=new();
    private void HidePickGraphic(GameObject obj)
    {
        if(obj!=null&&obj.activeSelf){_hiddenPickGraphics.Add(obj);obj.SetActive(false);}
    }
    private void GuestPickerNavigation(CombatChannel? c)
    {
        if(Time.unscaledTime<_nextPickNavigation)return;
        _nextPickNavigation=Time.unscaledTime+.35f;
        bool choosing=c!=null&&!c.IsHost&&c.PickRound!=0&&_submittedRound!=c.PickRound;
        if(!choosing&&!_returnFromPicker)return;

        var page=Object.FindObjectOfType<CharacterPage>();
        var main=Object.FindObjectOfType<Game::Wilson.UI.WSMainMenuPage>();
        if(!choosing){
            if(_configuredPage!=null&&_configuredRound!=0){
                foreach(var item in _configuredPage.GetComponentsInChildren<CharacterItemUI>(true)){
                    if(item.CharacterItem==null)continue;
                    item.SetForcedUnlockState(new Il2CppSystem.Nullable<Game::VampireSurvivors.UI.UIUnlockStates>());
                    item.CharacterItem.RefreshUnlockState();
                }
            }
            _configuredPage=null;
            foreach(var obj in _hiddenPickGraphics)if(obj!=null)obj.SetActive(true);
            _hiddenPickGraphics.Clear();_configuredRound=0;
            if(page!=null){if(NavigateOnce(page))page.Back();return;}
            if(main!=null){if(NavigateOnce(main))main.ReturnToSiloSelection();return;}
            if(_page!=null&&_page.isActiveAndEnabled){
                _returnFromPicker=false;
                if(c!=null&&_queuedChoiceRound!=0&&_queuedChoiceRound==c.PickRound)c.ChooseHero(_selectedPick);
                _queuedChoiceRound=0;
            }
            return;
        }
        _returnFromPicker=true;
        if(_overlay!=null)_overlay.SetActive(false);
        if(page==null){
            if(main!=null){var start=main._StartButtons.GetActiveItem();if(start!=null&&start.IsInteractable()&&NavigateOnce(main))start.onClick.Invoke();}
            else if(_page!=null&&_page.isActiveAndEnabled&&NavigateOnce(_page)){_page.SetSelectedSilo((Game::Wilson.Data.SiloType)c!.PickSilo);_page.EnterSelectedSilo();}
            return;
        }
        if((_configuredRound==c!.PickRound&&_configuredPage==page)||page._characterItemUIGroups==null||page._characterItemUIGroups.Count==0)return;
        var catalog=c.Catalog.Length>0?c.Catalog:c.PickRoster;
        foreach(var id in catalog){
            var type=(Game::VampireSurvivors.Data.CharacterType)id;
            if(!page._characterItemUIGroups.ContainsKey(type)&&page._dataManager._characterData.TryGetValue(type,out var data)&&data.Count>0)
                page.AddCharacter(new Game::VampireSurvivors.UI.CharacterItem(page._playerOptions,type,data[0]));
        }
        CharacterItemUI? first=null;
        foreach(var item in page.GetComponentsInChildren<CharacterItemUI>(false)){
            if(item.CharacterItem==null)continue;
            int id=(int)item.CharacterItem.CharacterType;
            if(Array.IndexOf(catalog,id)<0){HidePickGraphic(item.gameObject);continue;}
            bool available=Array.IndexOf(c.PickRoster,id)>=0;
            item.CharacterItem._unlockState=available?Game::VampireSurvivors.UI.UIUnlockStates.AVAILABLE:Game::VampireSurvivors.UI.UIUnlockStates.UNAVAILABLE;
            item.SetForcedUnlockState(new Il2CppSystem.Nullable<Game::VampireSurvivors.UI.UIUnlockStates>(item.CharacterItem._unlockState));
            item.Refresh(false);
            if(item._PriceGroup!=null)HidePickGraphic(item._PriceGroup.gameObject);
            if(available&&first==null)first=item;
        }
        foreach(var coin in Object.FindObjectsOfType<Game::VampireSurvivors.UI.CoinsUI>())HidePickGraphic(coin.gameObject);
        if(first!=null){first.Select();first.SetInfoPanel();}
        _configuredRound=c.PickRound;_configuredPage=page;
    }
    private static bool BeforeStage(Game::Wilson.UI.WSStageSelectPage __instance)
    {
        var menu=_instance;var c=menu?._combat;
        if(menu==null||c==null||!c.IsHost||menu._passingStage||c.Peers.Length==0)return true;
        if(menu._pendingStage!=null)return false;
        if(__instance._selectedStageItem==null||!__instance._selectedStageItem.Unlocked)return true;
        var config=Game::VampireSurvivors.AppStateMachine.Instance?.Options?.Config;
        int silo=(int)Game::Wilson.Framework.SiloManager.CurrentSilo;
        var ids=new System.Collections.Generic.SortedSet<int>();
        if(config?.UnlockedCharacters!=null)foreach(var character in config.UnlockedCharacters)
            if((int)character>=5000&&(int)character<5200&&(silo==0||((int)character<5100?1:2)==silo))ids.Add((int)character);
        c.PickSilo=silo;if(c.Catalog.Length==0)c.PickRoster=ids.ToArray();c.PickRound=DateTime.UtcNow.Ticks;
        c.ConfirmedPicks.Clear();menu._offeredSlots.Clear();menu._pendingStage=__instance;return false;
    }
    private void CloseRunPick()
    {
        if(_pickCanvas!=null){_pickCanvas.SetActive(false);Object.Destroy(_pickCanvas);}
        _pickCanvas=null;_shownRound=0;_lastPickStatus="";
    }
    private void EndRunPick()
    {
        var c=_combat!;
        c.PickRound=0;
        foreach(int peer in c.Peers)c.Send(peer,c.OfferPick());
        _pendingStage=null;_offeredSlots.Clear();CloseRunPick();
    }
    private void UpdateRunPick()
    {
        _instance=this;
        var c=_combat;
        if(c!=null&&!c.IsHost&&c.PickRound!=0&&c.Peers.Length==0)c.PickRound=0;
        GuestPickerNavigation(c);
        if(c==null||c.PickRound==0){if(_pickCanvas!=null)CloseRunPick();return;}
        if(c.IsHost)
        {
            if(_pendingStage==null||!_pendingStage.isActiveAndEnabled){EndRunPick();return;}
            var peers=c.Peers;
            foreach(var peer in peers)
            {
                var generation=c.Generation(peer);
                if(!_offeredSlots.TryGetValue(peer,out long previous)||previous!=generation)
                {_offeredSlots[peer]=generation;c.Send(peer,c.OfferPick());}
            }
            if(peers.All(p=>c.ConfirmedPicks.TryGetValue(p,out long g)&&g==c.Generation(p)))
            {
                var stage=_pendingStage;EndRunPick();
                _passingStage=true;try{stage.ConfirmStage();}finally{_passingStage=false;}
                return;
            }
        }
        if(_shownRound!=c.PickRound){_selectedPick=0;DrawRunPick();return;}
        if(c.IsHost&&_lastPickStatus!=PickStatus())DrawRunPick();
    }
    private string PickStatus()
    {
        var c=_combat!;
        return string.Join("   ",c.Peers.OrderBy(p=>p).Select(p=>"P"+(p+1)+"  "+(c.ConfirmedPicks.TryGetValue(p,out var g)&&g==c.Generation(p)?"✓":"…")));
    }
    private void DrawRunPick()
    {
        var c=_combat!;CloseRunPick();_shownRound=c.PickRound;
        if(!c.IsHost&&_submittedRound!=c.PickRound)return;
        _pickCanvas=new GameObject("Coop-Run-Hero-Picker");Object.DontDestroyOnLoad(_pickCanvas);
        var canvas=_pickCanvas.AddComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=32000;
        var scaler=_pickCanvas.AddComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;scaler.referenceResolution=new Vector2(1024,640);scaler.matchWidthOrHeight=.5f;
        _pickCanvas.AddComponent<GraphicRaycaster>();
        var shade=Surface(_pickCanvas.transform,"Shade",0,0,1,1,new Color(0,0,0,.8f));Stretch(shade.rectTransform);shade.raycastTarget=true;
        var rim=Surface(shade.transform,"Frame",0,0,720,352,Brass);
        var panel=Surface(rim.transform,"Panel",0,0,716,348,new Color(.11f,.10f,.09f));
        TextAt(panel.transform,"Выбор героя",0,137,660,44,28);
        if(c.IsHost||_submittedRound==c.PickRound)
        {
            _lastPickStatus=c.IsHost?PickStatus():"";
            TextAt(panel.transform,c.IsHost?_lastPickStatus:"✓  P"+(c.LocalSlot+1),0,15,640,52,24);
            if(c.IsHost)FlatButton(panel.transform,"НАЗАД",0,-115,230,46,EndRunPick);
            return;
        }
    }
    private void ConfirmRunHero()
    {
        var c=_combat;if(c==null||c.IsHost||c.PickRound==0||_submittedRound==c.PickRound)return;
        _queuedChoiceRound=c.PickRound;_submittedRound=c.PickRound;_guestHero=_selectedPick;c.LocalHeroChoice=_selectedPick;DrawRunPick();
    }
    private void StartRun()
    {
        if(_combat==null||!_combat.IsHost||_page==null)return;
        var start=_page.startButton.GetActiveItem();
        if(start==null)return;
        _overlay!.SetActive(false);start.onClick.Invoke();
    }

    private void CopyAddress()
    {
        string value=_combat!=null?_sessionCode?.text??"":_address?.text.Trim()??"";
        if(value.Length==0){SetStatus("Сначала создайте игру или введите код.");return;}
        GUIUtility.systemCopyBuffer=value;
        SetStatus("Код скопирован. Отправьте его другу.");
    }
    private void PasteAddress()
    {
        if(_address==null)return;
        string value=GUIUtility.systemCopyBuffer?.Trim()??"";
        if(value.Length==0){SetStatus("Буфер обмена пуст.");return;}
        if(value.Length>128){SetStatus("Код или адрес слишком длинный.");return;}
        if(_useSteam&&(!ulong.TryParse(value,out ulong code)||code==0))
        {SetStatus("Скопируйте числовой код лобби Steam без другого текста.");return;}
        _address.text=value;_editingAddress=true;_selectAddress=false;_addressCaret=value.Length;
        SetStatus("Код вставлен. Нажмите «Подключиться».");
    }

    public void OnGUI()
    {
        if(_overlay==null||!_overlay.activeSelf||_address==null)return;
        var e=Event.current;
        if(e.type!=EventType.KeyDown)return;
        bool control=e.control||e.command;
        if(_combat!=null){if(control&&e.keyCode==KeyCode.C){CopyAddress();e.Use();}return;}
        if(control&&e.keyCode==KeyCode.V){PasteAddress();e.Use();return;}
        if(control&&e.keyCode==KeyCode.C){CopyAddress();e.Use();return;}
        if(!_editingAddress)return;
        string value=_address.text;_addressCaret=Math.Min(_addressCaret,value.Length);
        if(e.keyCode==KeyCode.Return||e.keyCode==KeyCode.KeypadEnter){Join();e.Use();return;}
        if(control&&e.keyCode==KeyCode.A){_selectAddress=true;e.Use();return;}
        if(e.keyCode==KeyCode.LeftArrow){_addressCaret=Math.Max(0,_addressCaret-1);_selectAddress=false;}
        else if(e.keyCode==KeyCode.RightArrow){_addressCaret=Math.Min(value.Length,_addressCaret+1);_selectAddress=false;}
        else if(e.keyCode==KeyCode.Home){_addressCaret=0;_selectAddress=false;}
        else if(e.keyCode==KeyCode.End){_addressCaret=value.Length;_selectAddress=false;}
        else if(e.keyCode==KeyCode.Backspace||e.keyCode==KeyCode.Delete)
        {
            if(_selectAddress){value="";_addressCaret=0;_selectAddress=false;}
            else if(e.keyCode==KeyCode.Backspace&&_addressCaret>0){value=value.Remove(--_addressCaret,1);}
            else if(e.keyCode==KeyCode.Delete&&_addressCaret<value.Length)value=value.Remove(_addressCaret,1);
        }
        else if(!control&&e.character>=' '&&e.character!='\u007f'&&value.Length<128)
        {
            if(_selectAddress){value="";_addressCaret=0;_selectAddress=false;}
            value=value.Insert(_addressCaret++,e.character.ToString());
        }
        else return;
        _address.text=value;e.Use();
    }

    private void SelectTransport(bool steam)
    {
        if(_combat!=null||steam==_useSteam)return;
        _editingAddress=false;_selectAddress=false;
        Disconnect(); _useSteam = steam;
        _address!.text = "";
        RefreshTransportHint();
    }

    private void RefreshTransportHint()
    {
        
        if(_address!=null)_address.placeholder.Cast<TextMeshProUGUI>().text=CoopLanguage.Menu(_useSteam?"Код игры":"IP-адрес:7777");
    }

    private void Host()
    {
        Disconnect();
        try
        {
            var campaign=new CampaignTransfer(SaveIsolation.SaveRoot,true);
            _combat=new CombatChannel(true);GameplayRuntime.Instance?.Begin(_combat);
            if (_useSteam) { _steam = new SteamLobby(_events,campaign,_combat); _steam.Host(); }
            else { _lan = new LanLobby(_events,campaign,_combat); _lan.Host(7777);_lanAddress="";
                try{var ip=System.Net.Dns.GetHostAddresses(System.Net.Dns.GetHostName()).FirstOrDefault(a=>a.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork&&!System.Net.IPAddress.IsLoopback(a));if(ip!=null)_lanAddress=ip+":"+_lan.BoundPort;}
                catch(Exception e){Plugin.Logger.LogDebug("LAN address lookup: "+e.Message);} }
        }
        catch (Exception e) { Disconnect(); SetStatus(e.Message); }
    }

    private void Join()
    {
        string value = _address!.text.Trim();
        ulong code=0;int port=7777;
        string[] parts=value.Split(':');
        if(_useSteam)
        {
            if(!ulong.TryParse(value,out code)||code==0){SetStatus("Введите код игры, полученный от хоста.");return;}
        }
        else if(parts.Length>2||parts[0].Length==0||(parts.Length==2&&(!int.TryParse(parts[1],out port)||port<1||port>65535)))
        {SetStatus("Введите адрес в формате IP:порт.");return;}
        Disconnect();
        try
        {
            _joinedAddress=value;
            int session=_sessionGeneration;
            var campaign=new CampaignTransfer(Path.Combine(Plugin.ModRoot,"saves","replicas"),false,
                folder=>_campaigns.Enqueue((session,folder)));
            _combat=new CombatChannel(false){LocalHeroChoice=_guestHero};
            if(!_useSteam)
            {
                string keyFile=Path.Combine(Plugin.ModRoot,"lan-player-id.txt");
                if(File.Exists(keyFile)&&Guid.TryParseExact(File.ReadAllText(keyFile).Trim(),"N",out var id))
                    _combat.LocalIdentity=id.ToString("N");
                else File.WriteAllText(keyFile,_combat.LocalIdentity);
            }
            GameplayRuntime.Instance?.Begin(_combat);
            if (_useSteam)
            {
                _steam = new SteamLobby(_events,campaign,_combat); _steam.Join(code);
            }
            else
            {
                _lan = new LanLobby(_events,campaign,_combat); _lan.Join(parts[0], port);
            }
        }
        catch (Exception e) { Disconnect(); SetStatus(e.Message); }
    }

    internal static void LeaveGuestRun()
    {
        var menu=_instance;
        if(menu?._combat==null||menu._combat.IsHost)return;
        menu.Disconnect();menu._returnFromPicker=true;
        if(menu._page!=null&&menu._page.isActiveAndEnabled)menu.Open();
    }
    private void Disconnect()
    {
        CloseRunPick();_submittedRound=0;_queuedChoiceRound=0;_pendingStage=null;_offeredSlots.Clear();
        _sessionGeneration++;_pendingCampaign=null;
        _shownLobbyCode="";
        _lan?.Dispose(); _lan = null; _steam?.Dispose(); _steam = null;
        GameplayRuntime.Instance?.Stop();_combat=null;
        while(_campaigns.TryDequeue(out _)){}
        SaveIsolation.RestoreHost();
        while (_events.TryDequeue(out _)) { }
        SetStatus("Создайте игру или подключитесь к хосту.");
    }

    private void SetStatus(string text)
    {
        _lastStatus=text;
        if (_status != null) _status.text = CoopLanguage.Menu(text);
        Plugin.Logger.LogInfo("Lobby: " + text);
        if (_address != null && _steam != null && _steam.Code.Length > 0&&_shownLobbyCode!=_steam.Code)
        {_shownLobbyCode=_steam.Code;_address.text=_steam.Code;}
    }

    [HideFromIl2Cpp]
    private Button MakeButton(Transform parent, string caption, float x, float y, float w, float h, Action action)
    {
        var obj = Object.Instantiate(_template!.gameObject, parent); obj.name = "CoopButton-" + caption;
        foreach (var script in obj.GetComponentsInChildren<MonoBehaviour>(true))
            if (script.TryCast<Graphic>() == null && script.TryCast<Button>() == null) script.enabled = false;
        var button = obj.GetComponent<Button>(); button.enabled = true; button.interactable = true;
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener((UnityAction)(() => action()));
        foreach (var text in obj.GetComponentsInChildren<TextMeshProUGUI>(true)) text.gameObject.SetActive(false);
        foreach (var tr in obj.GetComponentsInChildren<RectTransform>(true))
            if (tr.name.IndexOf("glyph", StringComparison.OrdinalIgnoreCase) >= 0 || tr.name.IndexOf("hotkey", StringComparison.OrdinalIgnoreCase) >= 0)
                tr.gameObject.SetActive(false);
        Place(obj.GetComponent<RectTransform>(), x, y, w, h);
        var label = Text("Caption", obj.transform, caption, 23, new Color(.12f,.10f,.07f));
        Stretch(label.rectTransform, 8); label.alignment = TextAlignmentOptions.Center;
        label.enableAutoSizing = true; label.fontSizeMax = 23; label.fontSizeMin = 15;
        obj.SetActive(true); return button;
    }

    private TMP_InputField InputBox(Transform parent)
    {
        var root = MakeRect("HostAddress", parent); Place(root, 0, 91, 656, 46);
        var background=root.gameObject.AddComponent<Image>();background.color = new Color(.25f,.22f,.17f);background.raycastTarget=true;
        var viewport = MakeRect("Viewport", root); Stretch(viewport, 10);
        viewport.gameObject.AddComponent<RectMask2D>();
        var text = Text("Text", viewport, "", 23, new Color(.96f,.90f,.76f)); Stretch(text.rectTransform);
        text.alignment = TextAlignmentOptions.MidlineLeft;
        var placeholder = Text("Placeholder", viewport, "Код игры", 23, new Color(.6f,.56f,.46f)); Stretch(placeholder.rectTransform);
        placeholder.alignment = TextAlignmentOptions.MidlineLeft;
        var input = root.gameObject.AddComponent<TMP_InputField>();
        input.textViewport = viewport; input.textComponent = text; input.placeholder = placeholder;
        input.targetGraphic=background;input.interactable=true;input.readOnly=false;
        input.contentType=TMP_InputField.ContentType.Standard;input.richText=false;
        input.shouldHideSoftKeyboard=false;input.shouldHideMobileInput=false;
        input.characterLimit = 128; input.lineType = TMP_InputField.LineType.SingleLine;
        input.customCaretColor = true; input.caretColor = Color.white;
        // The game's Rewired UI module does not dispatch TMP text-editing events.
        // Keep native TMP rendering, but handle desktop key events in OnGUI.
        input.readOnly=true;input.enabled=false;
        _caretLabel=Text("InputCaret",viewport,"|",23,Color.white);
        _caretLabel.rectTransform.anchorMin=_caretLabel.rectTransform.anchorMax=new Vector2(0,.5f);
        _caretLabel.rectTransform.pivot=new Vector2(0,.5f);_caretLabel.rectTransform.sizeDelta=new Vector2(12,36);
        _caretLabel.gameObject.SetActive(false);
        return input;
    }

    private TextMeshProUGUI TextAt(Transform parent, string value, float x, float y, float w, float h, float size)
    { var t = Text("Label", parent, value, size, new Color(.93f,.89f,.8f)); Place(t.rectTransform,x,y,w,h); t.alignment = TextAlignmentOptions.Center; return t; }

    private TextMeshProUGUI Text(string name, Transform parent, string value, float size, Color color)
    {
        var rect = MakeRect(name,parent); var t = rect.gameObject.AddComponent<TextMeshProUGUI>();
        t.font = _font; t.text = CoopLanguage.Menu(value); t.fontSize = size; t.color = color; t.raycastTarget = false;
        t.enableWordWrapping = true; return t;
    }

    private static RectTransform MakeRect(string name, Transform parent)
    { var obj = new GameObject(name); var rect = obj.AddComponent<RectTransform>(); rect.SetParent(parent,false); rect.localScale = Vector3.one; return rect; }
    private static void Place(RectTransform r, float x, float y, float w, float h)
    { r.anchorMin=r.anchorMax=new Vector2(.5f,.5f); r.pivot=new Vector2(.5f,.5f); r.anchoredPosition=new Vector2(x,y); r.sizeDelta=new Vector2(w,h); r.localScale=Vector3.one; }
    private static void Stretch(RectTransform r, float inset=0)
    { SetRect(r,Vector2.zero,Vector2.one,new Vector2(inset,inset),new Vector2(-inset,-inset)); }
    private static void SetRect(RectTransform r, Vector2 min, Vector2 max, Vector2 lo, Vector2 hi)
    { r.anchorMin=min; r.anchorMax=max; r.offsetMin=lo; r.offsetMax=hi; r.localScale=Vector3.one; }

    private static void DumpTree(Transform root)
    {
        var b = new StringBuilder();
        foreach (var t in root.GetComponentsInChildren<RectTransform>(true))
        {
            string path=t.name; var parent=t.parent; while(parent!=null && parent.Pointer!=root.Pointer){path=parent.name+"/"+path;parent=parent.parent;}
            b.AppendLine(path+" active="+t.gameObject.activeInHierarchy+" pos="+t.anchoredPosition+" size="+t.rect.size);
        }
        File.WriteAllText(Path.Combine(Paths.BepInExRootPath,"coop-menu-tree.txt"),b.ToString());
    }

    public void OnDestroy() { _lan?.Dispose();_steam?.Dispose(); }
}
