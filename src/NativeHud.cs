extern alias Game;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using Page=Game::VampireSurvivors.MainGamePage;
using Hero=Game::VampireSurvivors.Objects.Characters.CharacterController;
using EquipmentPanel=Game::Wilson.UI.WSGameEquipmentPanel;
using LegacyPanel=Game::VampireSurvivors.UI.GameEquipmentPanel;
using Object=UnityEngine.Object;
namespace WarhammerCoop;
// UI pages and popups can be created lazily or kept inactive between uses.
// Track their native instances and check visibility at the point of use.
internal static class NativeMenuIndex
{
    private static readonly Dictionary<int,MonoBehaviour> Pages=new();
    private static float _nextPages;
    private static int _viewFrame=-1;
    internal static void Clear(){Pages.Clear();_nextPages=0;_viewFrame=-1;}
    internal static T? Page<T>(Func<T,bool>? accept=null) where T:Game::VampireSurvivors.UI.BaseUIPage
    {
        if(Time.unscaledTime>=_nextPages){
            Pages.Clear();
            foreach(var page in Object.FindObjectsByType<Game::VampireSurvivors.UI.BaseUIPage>(FindObjectsInactive.Include,FindObjectsSortMode.None))Pages[page.GetInstanceID()]=page;
            _nextPages=Time.unscaledTime+2;
        }
        if(_viewFrame!=Time.frameCount){
            _viewFrame=Time.frameCount;
            var views=Doozy.Engine.UI.UIView.VisibleViews;
            if(views!=null)foreach(var view in views){
                if(view==null)continue;
                var page=view.GetComponent<Game::VampireSurvivors.UI.BaseUIPage>();
                if(page!=null)Pages[page.GetInstanceID()]=page;
            }
        }
        return Find(Pages,accept);
    }
    internal static T? Popup<T>() where T:Game::VampireSurvivors.UI.BasePopup
    {
        var popups=Game::VampireSurvivors.PopupManager.Instance?._allPopups;
        if(popups!=null)for(int i=popups.Count-1;i>=0;i--){
            var popup=popups[i].Item2?._popup;
            if(popup!=null&&popup.gameObject.activeInHierarchy&&popup.TryCast<T>() is { } active)return active;
        }
        return null;
    }
    private static T? Find<T>(Dictionary<int,MonoBehaviour> registry,Func<T,bool>? accept) where T:MonoBehaviour
    {
        foreach(var item in registry.Values){
            if(item==null)continue;
            var typed=item.TryCast<T>();
            if(typed!=null&&typed.gameObject.activeInHierarchy&&(accept==null||accept(typed)))return typed;
        }
        return null;
    }
}
internal sealed partial class NativeHud
{
#if COOP_TEST
    private static readonly HashSet<string> _backdropsLogged=new();
#endif
    private Canvas? _canvas;
    private RectTransform? _root;
    private readonly Dictionary<int,Graphic> _graphics=new();
    private readonly Dictionary<int,GameObject> _panels=new();
    private readonly Dictionary<int,byte[]> _last=new();
    private readonly Dictionary<string,TMP_FontAsset> _fonts=new();
    private float _nextFontScan;
    private GameObject? _hidden;
    private Canvas? _hiddenCanvas;
    private HudFrame? _inputFrame;
    private float _nextEffectsDiagnostic;
    private static Sprite? _slotLock;
    private static float _nextLockSearch;
    private Page? _battlePage;
    private Canvas? _aspectMask;
    private float _nextAspectSearch;
    internal static void NormalizeBlockedSlots(GameObject panel)
    {
        if(_slotLock==null&&Time.unscaledTime>=_nextLockSearch){
            _nextLockSearch=Time.unscaledTime+2;
            _slotLock=Resources.FindObjectsOfTypeAll<Sprite>().FirstOrDefault(s=>s!=null&&s.name=="Element_Lock");
        }
        if(_slotLock==null)return;
        foreach(var item in panel.GetComponentsInChildren<Game::VampireSurvivors.UI.GameEquipmentPanelItem>(true))
        {
            var icon=item._BlockedIcon;
            if(icon==null||icon.sprite==null||icon.sprite.name!="no16")continue;
            icon.sprite=_slotLock;icon.preserveAspect=true;
        }
        foreach(var equipment in panel.GetComponentsInChildren<EquipmentPanel>(true))
        {
            if(equipment._characterController==null)continue;
            for(int i=0;i<equipment._spawnedWeaponSlots.Count;i++)
            {
                var icon=equipment._spawnedWeaponSlots[i]._BlockedIcon;
                if(icon==null)continue;
                if(icon.sprite!=_slotLock)icon.sprite=_slotLock;
                if(!icon.preserveAspect)icon.preserveAspect=true;
                if(!icon.gameObject.activeSelf)icon.gameObject.SetActive(true);
                bool blocked=i>=equipment._characterController.MaxWeaponCount;
                if(icon.enabled!=blocked)icon.enabled=blocked;
            }
        }
    }
#if COOP_TEST
    private int _diagnosedPage;
#endif
    internal bool ShowingPause=>_canvas!=null&&_canvas.enabled&&_inputFrame?.Paused==true;
    internal bool ShowingResults=>_inputFrame?.Results==true;
    internal Canvas? Canvas=>_canvas;
    internal void Forget(int slot)
    {_backdrops.Remove(slot);if(_panels.TryGetValue(slot,out var panel)&&panel!=null)DestroyPanel(panel);_panels.Remove(slot);_last.Remove(slot);}
    private static void DestroyPanel(GameObject panel)
    {
        // Initialize subscribes native delegates to the run's SignalBus, while
        // OnDestroy only removes the panel from a static lookup. Remove those
        // exact subscriptions before destroying a remote equipment panel.
        foreach(var component in panel.GetComponentsInChildren<MonoBehaviour>(true))
        {
            var ws=component.TryCast<EquipmentPanel>();var legacy=component.TryCast<LegacyPanel>();
            var bus=ws!=null?ws._signalBus:legacy!=null?legacy._signalBus:null;if(bus==null)continue;
            var subscriptions=new List<Zenject.SignalSubscriptionId>();
            foreach(var entry in bus._subscriptionMap)
            {
                var callback=entry.Key.Callback?.TryCast<Il2CppSystem.Delegate>();
                if(callback?.Target!=null&&callback.Target.Pointer==component.Pointer)subscriptions.Add(entry.Key);
            }
            foreach(var id in subscriptions)bus.UnsubscribeInternal(id,false);
        }
        Object.Destroy(panel);
    }
    internal void Clear()
    {
        ClearEffects();_backdrops.Clear();_battlePage=null;_aspectMask=null;_nextAspectSearch=0;
        foreach(var p in _panels.Values)if(p!=null)DestroyPanel(p);
        _panels.Clear();_last.Clear();_fonts.Clear();_nextFontScan=0;
        if(_hidden!=null)Object.Destroy(_hidden);_hidden=null;_hiddenCanvas=null;
        if(_root!=null)Object.Destroy(_root.gameObject);_root=null;_canvas=null;_graphics.Clear();
    }
    private sealed record Backdrop(int Page,float Width,float Height,HudElement[] Elements,HudMaterial[] Materials);
    private readonly Dictionary<int,Backdrop> _backdrops=new();
    private int _captureSlot;
    private Hero[] _barOwners=Array.Empty<Hero>();
    private Canvas[] _enemyCanvases=Array.Empty<Canvas>();
    private float _nextEnemyCanvasScan;
    internal byte[]? Capture(long scene,int slot,Hero hero,Func<Sprite,int> asset,CombatChoices choices,IEnumerable<Hero> players)
    {
        _captureSlot=slot;
        var f=new HudFrame{Scene=scene,Width=Screen.width,Height=Screen.height,ChoiceToken=choices.Token,Owner=choices.Owner};
        var results=NativeMenuIndex.Page<Game::Wilson.UI.WSGameOverPage>();
        if(results!=null&&results.isActiveAndEnabled){f.Results=true;_backdrops.Remove(slot);CaptureTree(results.transform,f,asset,new List<Transform>(),choices,false);return ChangedHud(slot,f);}
        var armory=VisibleModal();
        if(armory!=null){f.Paused=true;_backdrops.Remove(slot);CaptureTree(armory,f,asset,new List<Transform>(),choices,false);return ChangedHud(slot,f);}
        var weapons=NativeMenuIndex.Page<Game::Wilson.UI.WSWeaponSelectionPage>();
        if(weapons!=null){CaptureTree(weapons.transform,f,asset,new List<Transform>(),choices,false);return ChangedHud(slot,f);}
        if(choices.Discovery is { } modal)
        {
            _backdrops.Remove(slot);CaptureTree(modal,f,asset,new List<Transform>(),choices,false);CaptureParticles(modal,f,asset);
            return ChangedHud(slot,f);
        }
        var goals=NativeMenuIndex.Page<Game::Wilson.UI.WSUnlocksPage>();
        var equipment=NativeMenuIndex.Popup<Game::Wilson.UI.WSFullEquipmentPopup>();
        if(goals!=null||equipment!=null){
            f.Paused=true;_backdrops.Remove(slot);
            CaptureTree(goals!=null?goals.transform:equipment!.transform,f,asset,new List<Transform>(),choices,false);
            return ChangedHud(slot,f);
        }
        var pause=NativeMenuIndex.Page<Game::Wilson.UI.WSPausePage>();
        if(pause!=null&&pause.isActiveAndEnabled)
        {
            f.Paused=true;_backdrops.Remove(slot);CaptureTree(pause.transform,f,asset,new List<Transform>(),choices,false);
            return ChangedHud(slot,f);
        }
        var upgrade=choices.NativePageFor(slot);var chest=choices.NativeChest;
        int modalId=upgrade!=null?upgrade.GetInstanceID():chest!=null?chest.GetInstanceID():0;
        if(modalId!=0&&_backdrops.TryGetValue(slot,out var background)&&background.Page==modalId&&background.Width==f.Width&&background.Height==f.Height)
        {
            f.Elements.AddRange(background.Elements);f.Materials.AddRange(background.Materials);
            return CaptureChoiceOverlay(slot,f,asset,choices,upgrade,chest);
        }
        _backdrops.Remove(slot);
        if(_battlePage==null||!_battlePage.gameObject.activeInHierarchy)
            _battlePage=Resources.FindObjectsOfTypeAll<Page>().FirstOrDefault(p=>p!=null&&p.gameObject.activeInHierarchy&&p._ExperienceProgress!=null);
        var page=_battlePage;
        if(page==null)return null;
#if COOP_TEST
        if(_diagnosedPage!=page.GetInstanceID())
        {
            _diagnosedPage=page.GetInstanceID();var d=new StringBuilder();
            foreach(var panel in Resources.FindObjectsOfTypeAll<EquipmentPanel>())d.AppendLine("WS panel "+panel.name+" active="+panel.gameObject.activeInHierarchy+" owner="+(panel._characterController!=null?panel._characterController._PlayerIndex:-99)+" parent="+(panel.transform.parent!=null?panel.transform.parent.name:"none"));
            foreach(var panel in Resources.FindObjectsOfTypeAll<LegacyPanel>())d.AppendLine("Legacy panel "+panel.name+" active="+panel.gameObject.activeInHierarchy+" owner="+(panel._characterController!=null?panel._characterController._PlayerIndex:-99));
            foreach(var g in page.GetComponentsInChildren<Graphic>(true))
            {
                var im=g.TryCast<Image>();var text=g.TryCast<TextMeshProUGUI>();
                d.AppendLine(g.name+" parent="+(g.transform.parent!=null?g.transform.parent.name:"none")+" active="+g.gameObject.activeInHierarchy+" rect="+g.rectTransform.rect+" culled="+g.canvasRenderer.cull+(im!=null?" image="+im.type+" fill="+im.fillAmount+" sprite="+(im.sprite!=null?im.sprite.name:"none"):" text="+text?.text));
            }
            File.WriteAllText(Path.Combine(Plugin.ModRoot,"native-hud-probe.txt"),d.ToString());
        }
#endif
        var excluded=new List<Transform>();
        if(page._EquipmentPanelContainer!=null)excluded.Add(page._EquipmentPanelContainer);
        if(page._SceneTransitionFader!=null)excluded.Add(page._SceneTransitionFader.transform);
        if(page._GenericBlackoutFader!=null)excluded.Add(page._GenericBlackoutFader.transform);
        if(page._GenericBlackoutBackground!=null)excluded.Add(page._GenericBlackoutBackground.transform);
        if(page._CheatsPanel!=null)excluded.Add(page._CheatsPanel.transform);
        CaptureTree(page.transform,f,asset,excluded,choices,false);
        if((_aspectMask==null||!_aspectMask.isActiveAndEnabled)&&Time.unscaledTime>=_nextAspectSearch){
            _nextAspectSearch=Time.unscaledTime+1;
            _aspectMask=Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None).FirstOrDefault(c=>c!=null&&c.name=="AspectMask"&&c.isActiveAndEnabled);
        }
        if(_aspectMask!=null&&_aspectMask.isActiveAndEnabled)CaptureTree(_aspectMask.transform,f,asset,new List<Transform>(),choices,false);
        if(page._EquipmentPanelContainer==null)return null;
        var source=page._EquipmentPanelContainer.GetComponentsInChildren<EquipmentPanel>(true).FirstOrDefault(p=>p._characterController!=null&&p._characterController._PlayerIndex==0)
            ??page._EquipmentPanelContainer.GetComponentsInChildren<EquipmentPanel>(true).FirstOrDefault(p=>p.gameObject.activeInHierarchy);
        if(source==null)
        {
            var legacy=page._EquipmentPanelContainer.GetComponentsInChildren<LegacyPanel>(true).FirstOrDefault(p=>p._characterController!=null&&p._characterController._PlayerIndex==0)
                ??page._EquipmentPanelContainer.GetComponentsInChildren<LegacyPanel>(true).FirstOrDefault(p=>p.gameObject.activeInHierarchy);
            if(legacy!=null)CaptureEquipment(page,legacy.gameObject,slot,hero,f,asset,choices);
        }
        else CaptureEquipment(page,source.gameObject,slot,hero,f,asset,choices);
        var worldCamera=Camera.main;
        if(worldCamera!=null)
        {
            var center=worldCamera.WorldToViewportPoint(hero.transform.position);
            var shift=new Vector2(Screen.width*(.5f-center.x),Screen.height*(.5f-center.y));
            if(Time.unscaledTime>=_nextEnemyCanvasScan){
                _nextEnemyCanvasScan=Time.unscaledTime+.25f;
                _barOwners=Object.FindObjectsOfType<Game::VampireSurvivors.UI.Player.HealthBar>().Where(bar=>bar!=null&&bar._character!=null).Select(bar=>bar._character).ToArray();
                _enemyCanvases=Object.FindObjectsOfType<Canvas>().Where(canvas=>canvas.renderMode==RenderMode.WorldSpace&&canvas.GetComponentInParent<Game::VampireSurvivors.Objects.Characters.EnemyController>()!=null).ToArray();
            }
            foreach(var canvas in _enemyCanvases){
                if(canvas==null||!canvas.isActiveAndEnabled)continue;
                var enemy=canvas.GetComponentInParent<Game::VampireSurvivors.Objects.Characters.EnemyController>();
                if(enemy==null||enemy.IsDead||enemy.EnemyRenderer==null)continue;
                var origin=worldCamera.WorldToViewportPoint(enemy.EnemyRenderer.transform.position);
                float x=origin.x*Screen.width+shift.x,y=origin.y*Screen.height+shift.y;
                if(x< -80||x>Screen.width+80||y< -80||y>Screen.height+80)continue;
                int start=f.Elements.Count;
                CaptureTree(canvas.transform,f,asset,new List<Transform>(),choices,false,worldCamera,shift);
                foreach(var element in f.Elements.Skip(start).Where(e=>e.Parent==0)){
                    element.AnchorRenderer=enemy.EnemyRenderer.GetInstanceID();element.AnchorX=element.X-x;element.AnchorY=element.Y-y;
                }
            }
            foreach(var player in players.Concat(_barOwners).Where(p=>p!=null).GroupBy(p=>p.Pointer).Select(group=>group.First()))
                if(player!=null&&player.HealthBar!=null&&player.HealthBar.gameObject.activeInHierarchy&&player._CharacterRenderer!=null)
                {
                    player.HealthBar.Update();
                    int start=f.Elements.Count;
                    CaptureTree(player.HealthBar.transform,f,asset,new List<Transform>(),choices,false,worldCamera,shift);
                    var origin=worldCamera.WorldToViewportPoint(player._CharacterRenderer.transform.position);
                    foreach(var element in f.Elements.Skip(start).Where(e=>e.Parent==0))
                    {
                        element.AnchorRenderer=player._CharacterRenderer.GetInstanceID();
                        element.AnchorX=element.X-origin.x*Screen.width-shift.x;
                        element.AnchorY=element.Y-origin.y*Screen.height-shift.y;
                    }
                }
        }
        if(modalId!=0)_backdrops[slot]=new Backdrop(modalId,f.Width,f.Height,f.Elements.ToArray(),f.Materials.ToArray());
        return CaptureChoiceOverlay(slot,f,asset,choices,upgrade,chest);
    }
    private byte[]? CaptureChoiceOverlay(int slot,HudFrame f,Func<Sprite,int> asset,CombatChoices choices,Game::Wilson.UI.WSLevelUpPage? upgrade,Transform? chest)
    {
        if(upgrade!=null)CaptureTree(upgrade.transform,f,asset,new List<Transform>(),choices,true);
        if(chest!=null)
        {
            int first=f.Elements.Count;
            CaptureTree(chest,f,asset,new List<Transform>(),choices,true);
            if(slot!=choices.Owner)for(int i=first;i<f.Elements.Count;i++)f.Elements[i].Action=-1;
            CaptureParticles(chest,f,asset);
        }
        return ChangedHud(slot,f);
    }
    private static Transform? VisibleModal()=>NativeMenuIndex.Popup<Game::VampireSurvivors.App.UI.WSDialoguePopup>()?.transform??NativeMenuIndex.Page<Game::Wilson.UI.WSArmoryPage>()?.transform??NativeMenuIndex.Popup<Game::Wilson.UI.WSSimpleArmouryPopup>()?.transform;
    private static Button? ArmoryButton(Transform root)=>
        root.GetComponent<Game::Wilson.UI.WSWeaponSelectionPage>()?._ArmoryButtonGroup?.GetActiveItem()
        ??root.GetComponent<Game::Wilson.UI.WSLevelUpPage>()?._ArmoryButtonGroup?.GetActiveItem()
        ??root.GetComponent<Game::Wilson.UI.WSItemFoundPage>()?._ArmoryButton?.GetActiveItem()
        ??root.GetComponent<Game::Wilson.UI.WSMerchantUIPage>()?._ArmoryButtonGroup?.GetActiveItem();
    internal static void OpenVisibleArmory(){
        foreach(var root in new Transform?[]{Object.FindObjectOfType<Game::Wilson.UI.WSWeaponSelectionPage>()?.transform,Object.FindObjectOfType<Game::Wilson.UI.WSLevelUpPage>()?.transform,Object.FindObjectOfType<Game::Wilson.UI.WSItemFoundPage>()?.transform,Object.FindObjectOfType<Game::Wilson.UI.WSMerchantUIPage>()?.transform}){
            if(root==null||ArmoryButton(root) is not { } b||!b.isActiveAndEnabled||!b.IsInteractable())continue;
            if(root.GetComponent<Game::Wilson.UI.WSWeaponSelectionPage>() is { } weapons)weapons.OpenArmoryPopup();
            else if(root.GetComponent<Game::Wilson.UI.WSLevelUpPage>() is { } level)level.OpenArmoryPopup();
            else if(root.GetComponent<Game::Wilson.UI.WSItemFoundPage>() is { } found)found.OpenArmoryPopup();
            else if(root.GetComponent<Game::Wilson.UI.WSMerchantUIPage>() is { } merchant)merchant.OpenArmoryPopup();
            return;
        }
    }
    internal static void ClickArmory(int graphicId){
        var root=VisibleModal();if(root==null)return;
        var graphic=root.GetComponentsInChildren<Graphic>(false).FirstOrDefault(g=>g.GetInstanceID()==graphicId);
        var button=graphic?.GetComponentInParent<Button>();
        if(button!=null&&button.transform.IsChildOf(root)&&button.IsInteractable()){
            var manager=button.GetComponentInParent<Game::Wilson.UI.WSArmoryManager>();
            if(manager!=null&&button==manager.CloseButton&&root.GetComponent<Game::Wilson.UI.WSSimpleArmouryPopup>() is { } simple)Game::VampireSurvivors.PopupManager.ClosePopup(simple._ID);
            else if(manager!=null&&button==manager._DetailedViewButton)manager.OpenDetailedView();
            else button.onClick.Invoke();
        }else graphic?.GetComponentInParent<Game::Wilson.UI.WSArmoryItemUI>()?.Select();
    }
    internal byte[]? CaptureReport(long scene,int slot,Transform root,Func<Sprite,int> asset,CombatChoices choices)
    {
        _captureSlot=slot;
        var f=new HudFrame{Scene=scene,Results=true,Width=Screen.width,Height=Screen.height};
        CaptureTree(root,f,asset,new List<Transform>(),choices,false);
        return ChangedHud(slot,f);
    }
    private byte[]? ChangedHud(int slot,HudFrame f)
    {
        byte[] bytes=HudWire.Write(f);
        if(_last.TryGetValue(slot,out var previous)&&previous.SequenceEqual(bytes))return null;
        _last[slot]=bytes;return bytes;
    }
    private void CaptureEquipment(Page page,GameObject source,int slot,Hero hero,HudFrame f,Func<Sprite,int> asset,CombatChoices choices)
    {
        NormalizeBlockedSlots(source);
        // Early joiners already have a panel created by MainGamePage.Start.
        // Use its real inventory at the guest's primary HUD position.
        if(!_panels.ContainsKey(slot)&&EquipmentPanel._panels!=null&&EquipmentPanel._panels.TryGetValue(hero,out var native)&&native!=null)
        {
            if(native.gameObject.activeInHierarchy)
            {
                NormalizeBlockedSlots(native.gameObject);
                var canvas=source.GetComponentInParent<Canvas>();
                var panelCamera=canvas!=null&&canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.worldCamera:null;
                var offset=RectTransformUtility.WorldToScreenPoint(panelCamera,source.transform.position)
                    -RectTransformUtility.WorldToScreenPoint(panelCamera,native.transform.position);
                CaptureTree(native.transform,f,asset,new List<Transform>(),choices,false,null,offset);
            }
            return;
        }
        if(_hidden==null)
        {
            _hidden=new GameObject("Coop-Native-Inventory-Source");
            _hidden.SetActive(false);_hiddenCanvas=_hidden.AddComponent<Canvas>();_hiddenCanvas.renderMode=RenderMode.ScreenSpaceOverlay;
            _hidden.AddComponent<CanvasGroup>().alpha=0;
            var scaler=_hidden.AddComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ConstantPixelSize;
            var sourceCanvas=source.GetComponentInParent<Canvas>();scaler.scaleFactor=sourceCanvas!=null?sourceCanvas.scaleFactor:1;
        }
        if(!_panels.TryGetValue(slot,out var panel)||panel==null)
        {
            panel=Object.Instantiate(page._PlayerEquipmentPanelPrefab,_hidden.transform,false);
            panel.name="Coop-Inventory-Player-"+slot;
            var ws=panel.GetComponentInChildren<EquipmentPanel>(true);var old=panel.GetComponentInChildren<LegacyPanel>(true);
            if(ws!=null){ws.Construct(page._signalBus,page._playerOptions,page._dataManager);ws.Initialize(hero,false);}
            if(old!=null){old.Construct(page._signalBus,page._playerOptions,page._dataManager);old.Initialize(hero,false);}
            panel.SetActive(true);_panels[slot]=panel;_hidden.SetActive(true);
            NormalizeBlockedSlots(panel);
#if COOP_TEST
            File.WriteAllText(Path.Combine(Plugin.ModRoot,"inventory-source-"+slot+".txt"),string.Join("\n",panel.GetComponentsInChildren<Graphic>(true).Select(g=>
                g.name+" parent="+g.transform.parent?.name+" active="+g.gameObject.activeInHierarchy+" enabled="+g.enabled+" alpha="+g.color.a+" rendererAlpha="+g.canvasRenderer.GetAlpha()+" culled="+g.canvasRenderer.cull+
                (g.TryCast<Image>() is Image im?" sprite="+im.sprite?.name+" texture="+im.sprite?.texture?.name+" asset="+(im.sprite!=null?asset(im.sprite):0):""))));
#endif
        }
        // Native inventory signals rebuild slots after every acquired item.
        // Normalize again before capture, not just when cloning the panel.
        NormalizeBlockedSlots(panel);
        var rect=panel.GetComponent<RectTransform>();var original=source.GetComponent<RectTransform>();
        var originalCanvas=original.GetComponentInParent<Canvas>();
        var camera=originalCanvas!=null&&originalCanvas.renderMode!=RenderMode.ScreenSpaceOverlay?originalCanvas.worldCamera:null;
        var corners=new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);original.GetWorldCorners(corners);
        var a=RectTransformUtility.WorldToScreenPoint(camera,corners[0]);var b=RectTransformUtility.WorldToScreenPoint(camera,corners[2]);
        float factor=_hiddenCanvas!.scaleFactor;
        rect.anchorMin=rect.anchorMax=Vector2.zero;rect.pivot=original.pivot;rect.sizeDelta=original.rect.size;
        rect.anchoredPosition=RectTransformUtility.WorldToScreenPoint(camera,original.position)/factor;
        // Native layout roots may have zero width while their slots overflow the root.
        // Derive the scale from the transform, never from the root's rectangle width.
        float sourceFactor=originalCanvas!=null?originalCanvas.scaleFactor:1;
        var relativeScale=originalCanvas!=null?originalCanvas.transform.InverseTransformVector(original.TransformVector(Vector3.one)):original.lossyScale;
        rect.localScale=new Vector3(Math.Abs(relativeScale.x)*sourceFactor/factor,Math.Abs(relativeScale.y)*sourceFactor/factor,1);
        LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
        CaptureTree(rect,f,asset,new List<Transform>(),choices,false);
    }
    private void CaptureTree(Transform root,HudFrame f,Func<Sprite,int> asset,List<Transform> excluded,CombatChoices choices,bool upgrade,Camera? worldCamera=null,Vector2 shift=default)
    {
        var pause=root.GetComponent<Game::Wilson.UI.WSPausePage>();
        var treasurePage=root.GetComponent<Game::Wilson.UI.WSOpenTreasurePage>();
        var unlocks=root.GetComponent<Game::Wilson.UI.WSUnlocksPage>();
        var popup=root.GetComponent<Game::Wilson.UI.WSFullEquipmentPopup>();
        var recap=root.GetComponent<Game::VampireSurvivors.UI.WSBattleReportRecapPage>();
        var openArmory=ArmoryButton(root);
        var dialogue=root.GetComponent<Game::VampireSurvivors.App.UI.WSDialoguePopup>();
        bool inArmory=root.GetComponent<Game::Wilson.UI.WSArmoryPage>()!=null||root.GetComponent<Game::Wilson.UI.WSSimpleArmouryPopup>()!=null;
        var alphaByTransform=new Dictionary<IntPtr,float>();
        float Opacity(Transform node){
            if(alphaByTransform.TryGetValue(node.Pointer,out var value))return value;
            value=node.GetComponent<CanvasGroup>()?.alpha??1f;
            if(node.Pointer!=root.Pointer&&node.parent!=null)value*=Opacity(node.parent);
            alphaByTransform[node.Pointer]=value;return value;
        }
        var corners=new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
        var masks=new Dictionary<IntPtr,int>();
        int ParentMask(Transform? parent){
            if(parent==null)return 0;
            if(masks.TryGetValue(parent.Pointer,out int id))return id;
            var boundary=parent.GetComponent<Canvas>();
            if(boundary==null||!boundary.overrideSorting){
                var mask=parent.GetComponent<Mask>();
                if(mask!=null&&mask.enabled)id=parent.GetComponent<Graphic>()?.GetInstanceID()??0;
                else if(parent.Pointer!=root.Pointer)id=ParentMask(parent.parent);
            }
            masks[parent.Pointer]=id;return id;
        }
        foreach(var g in root.GetComponentsInChildren<Graphic>(false).OrderBy(g=>g.canvas!=null?(g.canvas.overrideSorting?g.canvas.sortingOrder:g.canvas.rootCanvas.sortingOrder):0).ThenBy(g=>g.depth))
        {
            if(g==null||!g.enabled||!g.gameObject.activeInHierarchy||excluded.Any(t=>g.transform==t||g.transform.IsChildOf(t)))continue;
            var image=g.TryCast<Image>();var text=g.TryCast<TextMeshProUGUI>();var raw=g.TryCast<RawImage>();if(image==null&&text==null&&raw==null)continue;
            if(treasurePage!=null&&image!=null)
            {
                string shader=image.material!=null&&image.material.shader!=null?image.material.shader.name:"";
#if COOP_TEST
                if(_backdropsLogged.Add("chest:"+g.GetInstanceID()))Plugin.Logger.LogInfo("Chest graphic: "+g.name+" shader="+shader+" sprite="+(image.sprite!=null?image.sprite.name:"none"));
#endif
            }
            // These shader-only overlays have no sprite; rendering them with the
            // default UI material would turn a vignette into an opaque rectangle.

            var color=g.color;
            color.a*=Opacity(g.transform);
            if(color.a<=.001f)continue;
            g.rectTransform.GetWorldCorners(corners);
            var canvas=g.canvas;
            var camera=canvas!=null&&canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:
                canvas!=null&&canvas.renderMode==RenderMode.ScreenSpaceCamera?canvas.worldCamera:
                worldCamera??(canvas!=null?canvas.worldCamera:null);
            var a=RectTransformUtility.WorldToScreenPoint(camera,corners[0]);var b=RectTransformUtility.WorldToScreenPoint(camera,corners[2]);
            var topLeft=RectTransformUtility.WorldToScreenPoint(camera,corners[1]);
            var bottomRight=RectTransformUtility.WorldToScreenPoint(camera,corners[3]);
            if(worldCamera!=null&&canvas!=null&&canvas.renderMode==RenderMode.WorldSpace)
            {
                var av=worldCamera.WorldToViewportPoint(corners[0]);var bv=worldCamera.WorldToViewportPoint(corners[2]);
                a=new Vector2(av.x*Screen.width,av.y*Screen.height);b=new Vector2(bv.x*Screen.width,bv.y*Screen.height);
            }
            float width=worldCamera!=null&&canvas!=null&&canvas.renderMode==RenderMode.WorldSpace?Math.Abs(b.x-a.x):Vector2.Distance(a,bottomRight);
            float height=worldCamera!=null&&canvas!=null&&canvas.renderMode==RenderMode.WorldSpace?Math.Abs(b.y-a.y):Vector2.Distance(a,topLeft);
            // Native animations hide whole branches by scaling them to zero.
            // TMP overflow would otherwise draw their text at full size remotely.
            if(width<.5f||height<.5f)continue;
            var e=new HudElement{Id=g.GetInstanceID(),X=(a.x+b.x)/2+shift.x,Y=(a.y+b.y)/2+shift.y,W=width,H=height,Angle=g.rectTransform.eulerAngles.z,Color=Pack(color)};
            e.Tween=upgrade;
            if(text==null)e.Material=CaptureMaterial(g.material,f,asset);
#if COOP_TEST
            if(upgrade&&image!=null&&e.W>=Screen.width*.8f&&e.H>=Screen.height*.8f&&_backdropsLogged.Add(g.name))
                Plugin.Logger.LogInfo("Native upgrade backdrop: "+g.name+" sprite="+(image.overrideSprite!=null?image.overrideSprite.name:"none")+" shader="+(image.material!=null&&image.material.shader!=null?image.material.shader.name:"none")+" color="+color);
#endif
            var mask=g.GetComponent<Mask>();
            var maskable=g.TryCast<MaskableGraphic>();e.Maskable=maskable==null||maskable.maskable;
#if COOP_TEST
            if(treasurePage!=null&&_backdropsLogged.Add("clip:"+g.GetInstanceID()))
                Plugin.Logger.LogInfo("Chest clip: "+g.name+" maskable="+e.Maskable+" parent="+(maskable?.m_ParentMask!=null?maskable.m_ParentMask.name+" padding="+maskable.m_ParentMask.padding:"none")+" canvas="+(canvas!=null?canvas.name+" override="+canvas.overrideSorting:"none"));
#endif
            if(mask!=null&&mask.enabled){e.Mask=1;e.ShowMaskGraphic=mask.showMaskGraphic;}
            // Use Unity's effective clip parent. A Canvas with overrideSorting
            // breaks clipping inheritance even when a mask is an ancestor.
            if(maskable!=null&&maskable.maskable&&maskable.m_ParentMask!=null)
                e.Parent=CaptureRectMask(maskable.m_ParentMask,f,camera,root);
            if(e.Parent==0&&e.Maskable)e.Parent=ParentMask(g.transform.parent);
            if(image!=null)
            {
                e.Kind=0;e.Asset=image.overrideSprite!=null?asset(image.overrideSprite):0;e.ImageType=(int)image.type;e.Fill=image.fillAmount;
                e.FillMethod=(int)image.fillMethod;e.FillOrigin=image.fillOrigin;e.Clockwise=image.fillClockwise;e.PreserveAspect=image.preserveAspect;e.PixelsPerUnit=image.pixelsPerUnitMultiplier;
                if(upgrade)CaptureAnimation(g,e,asset);
            }
            else if(raw!=null)
            {
                e.Kind=2;e.Asset=TextureAsset(raw.texture??(raw.material!=null?raw.material.mainTexture:null),asset);
                var uv=raw.uvRect;e.UvX=uv.x;e.UvY=uv.y;e.UvW=uv.width;e.UvH=uv.height;
            }
            else
            {
                e.Kind=1;e.Text=text!.text;
                var nativeTerm=g.GetComponent<I2.Loc.Localize>()?.Term;
                if(!string.IsNullOrEmpty(nativeTerm)&&CoopLanguage.Render("",nativeTerm)==e.Text)e.Term=nativeTerm;
                else CoopLanguage.Capture(e);
                e.Font=text.font!=null?text.font.name:"";e.FontSize=text.fontSize*height/Math.Max(.001f,g.rectTransform.rect.height);
                e.Alignment=(int)text.alignment;e.Style=(int)text.fontStyle;
                e.WordWrap=text.enableWordWrapping;
            }
            if(upgrade)e.Action=choices.IndexOf(g.transform);
            var button=g.GetComponentInParent<Button>();
            if(upgrade&&button!=null)
            {
                var chest=button.GetComponentInParent<Game::Wilson.UI.WSOpenTreasurePage>();
                if(chest!=null)
                {
                    if(button.gameObject==chest.OpenButton||button.transform.IsChildOf(chest.OpenButton.transform))e.Action=90;
                    else if(button.gameObject==chest.DoneButton||button.transform.IsChildOf(chest.DoneButton.transform))e.Action=91;
                }
            }
            if(!upgrade&&button!=null&&button.IsInteractable())
            {
                if(pause!=null)
                {
                    if(button==pause._ResumeButton?.GetActiveItem())e.Action=100;
                    else if(button==pause._MapButton?.GetActiveItem())e.Action=99;
                    else if(button==pause._ZoomInMapButton?.GetActiveItem())e.Action=98;
                    else if(button==pause._ZoomOutMapButton?.GetActiveItem())e.Action=97;
                    else if(button==pause._StatsButton?.GetActiveItem())e.Action=102;
                    else if(button==pause._OptionsButton?.GetActiveItem())e.Action=103;
                    else if(button==pause._UnlocksButton?.GetActiveItem())e.Action=104;
                    else if(button==pause._ArmoryButton?.GetActiveItem())e.Action=105;
                    else if(button==pause._ArcanaButton?.GetActiveItem())e.Action=106;
                    else if(button==pause._NextTabButton?.GetActiveItem())e.Action=107;
                    else if(button==pause._PreviousTabButton?.GetActiveItem())e.Action=108;
                    else if(button==pause._QuitButton?.GetActiveItem())e.Action=109;
                    else if(button.GetComponentInParent<Game::Wilson.UI.WSEquipmentRowElement>() is { } row&&button==row._ViewAllButton)e.Action=110;
                }
                else if(f.Paused&&popup!=null&&button==popup._CloseButton?.GetActiveItem())e.Action=111;
                else if(f.Paused&&unlocks!=null&&button.name.IndexOf("Back",StringComparison.OrdinalIgnoreCase)>=0)e.Action=111;
                else if(f.Results&&recap!=null&&button==recap._NextButton?.GetActiveItem())e.Action=101;
                else if(button.GetComponentInParent<Game::Wilson.UI.WSGameOverPage>() is { } end&&button==end._QuitButton?.GetActiveItem())e.Action=101;
                else if(button.gameObject.name.IndexOf("Pause",StringComparison.OrdinalIgnoreCase)>=0)e.Action=100;
            }
            if(f.Paused&&unlocks!=null&&e.Action<0&&
                ((button!=null&&button.IsInteractable())||g.GetComponentInParent<Game::Wilson.UI.WSUnlocksListItemUI>()!=null))e.Action=112;
            if(choices.Discovery==root)e.Action=choices.Owner==_captureSlot?choices.DiscoveryAction(g.transform):-1;
            if(button!=null&&button.IsInteractable()){if(button==openArmory)e.Action=113;else if(inArmory||button==dialogue?._CloseButton?.GetActiveItem())e.Action=114;}
            if(inArmory&&g.GetComponentInParent<Game::Wilson.UI.WSArmoryItemUI>() is { } cell&&cell.IsInteractable())e.Action=114;
            f.Elements.Add(e);
        }
    }
    private static int CaptureRectMask(RectMask2D mask,HudFrame f,Camera? camera,Transform root)
    {
        int id=mask.GetInstanceID();if(f.Elements.Any(e=>e.Id==id))return id;
        var rect=mask.GetComponent<RectTransform>();
        var corners=new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);rect.GetWorldCorners(corners);
        var a=RectTransformUtility.WorldToScreenPoint(camera,corners[0]);var b=RectTransformUtility.WorldToScreenPoint(camera,corners[2]);
        var e=new HudElement{Id=id,Mask=2,X=(a.x+b.x)/2,Y=(a.y+b.y)/2,
            W=Vector2.Distance(a,RectTransformUtility.WorldToScreenPoint(camera,corners[3])),
            H=Vector2.Distance(a,RectTransformUtility.WorldToScreenPoint(camera,corners[1])),Angle=rect.eulerAngles.z};
        f.Elements.Add(e);
        for(var p=rect.parent;p!=null;p=p.parent)
        {
            var ancestor=p.GetComponent<RectMask2D>();if(ancestor!=null&&ancestor.enabled){e.Parent=CaptureRectMask(ancestor,f,camera,root);break;}
            var graphicMask=p.GetComponent<Mask>();if(graphicMask!=null&&graphicMask.enabled){var graphic=p.GetComponent<Graphic>();if(graphic!=null)e.Parent=graphic.GetInstanceID();break;}
            if(p.Pointer==root.Pointer)break;
        }
        return id;
    }
    internal void Apply(HudFrame f,Dictionary<int,Sprite> assets,Action<int,long> action)
    {
        if(f.Materials.Count>0&&Time.unscaledTime>=_nextEffectsDiagnostic&&Environment.GetCommandLineArgs().Contains("--wh-coop-diagnostics"))
        {
            _nextEffectsDiagnostic=Time.unscaledTime+4;
            Diagnostics.Write("guest-hud-effects.txt",string.Join("\n",f.Elements.Select(e=>$"{e.Id} kind={e.Kind} parent={e.Parent} mask={e.Mask} xy={e.X},{e.Y} size={e.W},{e.H} angle={e.Angle} material={e.Material} asset={e.Asset} text={e.Text}"))+"\nMATERIALS\n"+string.Join("\n",f.Materials.Select(m=>$"{m.Id} {m.Name} {m.Shader}"))+"\nPARTICLES\n"+string.Join("\n",f.Particles.Select(p=>$"{p.Id} {p.Path} xy={p.X},{p.Y} scale={p.Sx},{p.Sy}")));
        }
        // Searching all loaded Unity objects once per text label stalls the
        // receiving main thread. Resolve the shared font table once instead.
        if(Time.unscaledTime>=_nextFontScan)
        {
            _nextFontScan=Time.unscaledTime+5;
            foreach(var font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                if(font!=null)_fonts[font.name]=font;
        }
        _inputFrame=f;
        EnsureCanvas();_canvas!.enabled=true;
        var scaler=_root!.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(f.Width,f.Height);scaler.matchWidthOrHeight=.5f;
        var live=new HashSet<int>();var elements=f.Elements.ToDictionary(e=>e.Id);
        // Create all widgets before resolving mask parents.
        foreach(var e in f.Elements)
            if(!_graphics.TryGetValue(e.Id,out var existing)||existing==null)
            {
                var obj=new GameObject("Native-HUD-"+e.Id);obj.AddComponent<RectTransform>().SetParent(_root,false);
                var graphic=e.Kind==0?obj.AddComponent<Image>().Cast<Graphic>():e.Kind==2?obj.AddComponent<RawImage>().Cast<Graphic>():obj.AddComponent<TextMeshProUGUI>().Cast<Graphic>();
                graphic.raycastTarget=false;_graphics[e.Id]=graphic;
            }
        foreach(var e in f.Elements)
        {
            live.Add(e.Id);
            if(!_graphics.TryGetValue(e.Id,out var g)||g==null)
            {
                var obj=new GameObject("Native-HUD-"+e.Id);var rt=obj.AddComponent<RectTransform>();rt.SetParent(_root,false);
                g=e.Kind==0?obj.AddComponent<Image>():e.Kind==2?obj.AddComponent<RawImage>():obj.AddComponent<TextMeshProUGUI>();g.raycastTarget=false;_graphics[e.Id]=g;
            }
            var rect=g.rectTransform;bool nested=e.Parent!=0&&elements.TryGetValue(e.Parent,out var parentElement)&&_graphics.ContainsKey(e.Parent);
            var parent=nested?_graphics[e.Parent].transform:_root;
            if(rect.parent==null||rect.parent.Pointer!=parent.Pointer)rect.SetParent(parent,false);
            rect.anchorMin=rect.anchorMax=nested?new Vector2(.5f,.5f):Vector2.zero;rect.pivot=new Vector2(.5f,.5f);
            var position=nested?new Vector2(e.X-elements[e.Parent].X,e.Y-elements[e.Parent].Y):new Vector2(e.X,e.Y);
            float parentAngle=nested?elements[e.Parent].Angle:0;
            if(nested)position=Quaternion.Euler(0,0,-parentAngle)*position;
            SetGeometry(g,e,position,parentAngle);
            rect.SetAsLastSibling();
            if(e.Kind!=1)ApplyMaterial(g,e.Material,f);
            var maskable=g.TryCast<MaskableGraphic>();if(maskable!=null)maskable.maskable=e.Maskable;
            var clipping=g.GetComponent<Mask>();if(e.Mask==1){if(clipping==null)clipping=g.gameObject.AddComponent<Mask>();clipping.enabled=true;clipping.showMaskGraphic=e.ShowMaskGraphic;}else if(clipping!=null)clipping.enabled=false;
            var rectClipping=g.GetComponent<RectMask2D>();if(e.Mask==2){if(rectClipping==null)rectClipping=g.gameObject.AddComponent<RectMask2D>();rectClipping.enabled=true;}else if(rectClipping!=null)rectClipping.enabled=false;
            var img=g.TryCast<Image>();
            if(img!=null)
            {
                img.sprite=e.Asset>0&&assets.TryGetValue(e.Asset,out var sprite)?sprite:null;
                img.enabled=e.Asset==0||img.sprite!=null;img.type=(Image.Type)e.ImageType;img.fillMethod=(Image.FillMethod)e.FillMethod;
                img.fillOrigin=e.FillOrigin;img.fillAmount=e.Fill;img.fillClockwise=e.Clockwise;img.preserveAspect=e.PreserveAspect;img.pixelsPerUnitMultiplier=Math.Max(.001f,e.PixelsPerUnit);
            }
            else if(e.Kind==2)
            {
                var raw=g.Cast<RawImage>();raw.texture=e.Asset>0&&assets.TryGetValue(e.Asset,out var sprite)?sprite.texture:null;
                raw.enabled=raw.texture!=null;
                var oldUv=raw.uvRect;
                _uvMotion[e.Id]=(new Vector4(oldUv.x,oldUv.y,oldUv.width,oldUv.height),new Vector4(e.UvX,e.UvY,e.UvW,e.UvH),Time.unscaledTime);
                if(!e.Tween)raw.uvRect=new Rect(e.UvX,e.UvY,e.UvW,e.UvH);
            }
            else
            {
                var label=g.Cast<TextMeshProUGUI>();string display=CoopLanguage.Display(e);if(label.text!=display)label.text=display;
                if(label.fontSize!=e.FontSize)label.fontSize=e.FontSize;label.enableAutoSizing=false;label.alignment=(TextAlignmentOptions)e.Alignment;label.fontStyle=(FontStyles)e.Style;
                if(_fonts.TryGetValue(e.Font,out var font)&&font!=null&&label.font!=font)label.font=font;
                label.overflowMode=TextOverflowModes.Overflow;label.margin=Vector4.zero;
                label.enableWordWrapping=e.WordWrap;
            }
            // HandlePointer routes the selection to the host. A replica has no
            // local Selectable or native reward callback to activate on submit.
            g.raycastTarget=false;
        }
        foreach(int stale in _graphics.Keys.Where(id=>!live.Contains(id)).ToArray()){Object.Destroy(_graphics[stale].gameObject);_graphics.Remove(stale);}
        ApplyParticles(f);
        _effectsFrame=f;_effectsReceivedAt=Time.unscaledTime;
    }
    internal void HandlePointer(Action<int,long> action)
    {
        if(!Application.isFocused||_inputFrame==null||_canvas==null||!_canvas.enabled||!Input.GetMouseButtonUp(0))return;
        var f=_inputFrame;
        if(_root==null||!RectTransformUtility.ScreenPointToLocalPointInRectangle(_root,Input.mousePosition,null,out var point))return;
        float x=point.x-_root.rect.xMin,y=point.y-_root.rect.yMin;
        for(int i=f.Elements.Count-1;i>=0;i--)
        {
            var e=f.Elements[i];if(e.Action<0||e.W<=0||e.H<=0)continue;
            if(Math.Abs(x-e.X)<=e.W*.5f&&Math.Abs(y-e.Y)<=e.H*.5f){action(e.Action,(e.Action==112||e.Action==114)?e.Id:f.ChoiceToken);return;}
        }
    }
    internal void AnchorWorld(Camera camera,Func<long,Vector3?> position)
    {
        var f=_inputFrame;if(f==null||_canvas==null||!_canvas.enabled)return;
        foreach(var e in f.Elements)
        {
            if(e.AnchorRenderer==0||!_graphics.TryGetValue(e.Id,out var g)||g==null)continue;
            var world=position(e.AnchorRenderer);if(!world.HasValue){g.enabled=false;continue;}
            g.enabled=true;
            var viewport=camera.WorldToViewportPoint(world.Value);
            g.rectTransform.anchoredPosition=new Vector2(viewport.x*f.Width+e.AnchorX,viewport.y*f.Height+e.AnchorY);
        }
    }
    private void EnsureCanvas()
    {
        if(_root!=null)return;
        var obj=new GameObject("Coop-Native-HUD");Object.DontDestroyOnLoad(obj);_root=obj.AddComponent<RectTransform>();
        _canvas=obj.AddComponent<Canvas>();_canvas.renderMode=RenderMode.ScreenSpaceOverlay;_canvas.sortingOrder=30000;
        obj.AddComponent<CanvasScaler>();obj.AddComponent<GraphicRaycaster>();
    }
    internal void DismissEarlierChoice(long token){if(_inputFrame!=null&&_inputFrame.Owner>=0&&_inputFrame.ChoiceToken<token)Hide();}
    internal void Hide(){_inputFrame=null;if(_canvas!=null)_canvas.enabled=false;HideEffects();}
    private static uint Pack(Color c){var x=(Color32)c;return(uint)(x.r|(x.g<<8)|(x.b<<16)|(x.a<<24));}
    private static Color Unpack(uint c)=>new Color32((byte)c,(byte)(c>>8),(byte)(c>>16),(byte)(c>>24));
}
