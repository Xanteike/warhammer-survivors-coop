extern alias Game;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Page=Game::Wilson.UI.WSLevelUpPage;
using Item=Game::Wilson.UI.WSLevelUpItemUI;
using GM=Game::VampireSurvivors.Framework.GameManager;
using Chest=Game::Wilson.UI.WSOpenTreasurePage;

namespace WarhammerCoop;
internal sealed class CombatChoices
{
    private static CombatChoices? _host;
    private static bool _installed;
    private bool _applying;
    private Page? _page;
    private Item[] _items=Array.Empty<Item>();
    private long _token;
    private string _signature="";
    private int _owner=-1;
    private readonly Dictionary<int,long> _sent=new();
    private string[] _labels=Array.Empty<string>();
    private bool _submitted;
    private float _submittedAt;
    private int _keyboardChoice;
    private Chest? _chest;
    private Game::Wilson.UI.WSItemFoundPage? _found;
    private Game::Wilson.UI.WSCharacterFoundPage? _rescue;
    internal Transform? Discovery=>_found!=null?_found.transform:_rescue!=null?_rescue.transform:null;
    internal Button? DiscoveryButton(int action)=>action switch
    {
        92=>_found?._GetButton?.GetActiveItem(),93=>_found?._DiscardButton?.GetActiveItem(),
        94=>_rescue?._charAnimation?.canReveal==true?_rescue._charAnimation.okButton:null,95=>_rescue?._charAnimation?.canCollect==true?_rescue._charAnimation.doneButton:null,_=>null
    };
    internal int DiscoveryAction(Transform graphic)
    {
        var b=graphic.GetComponentInParent<Button>();
        if(b==null||!b.isActiveAndEnabled||!b.IsInteractable())return -1;
        for(int i=92;i<=95;i++)if(DiscoveryButton(i)==b)return i;
        return -1;
    }
    private long _lastAcceptedToken=-1;
    private readonly Dictionary<int,GameObject> _suggestions=new();
    private readonly Dictionary<int,Sprite> _portraits=new();
    private readonly Dictionary<int,float> _suggestedAt=new();
    private float _lastSuggestionAt=-100;
    internal long Token=>_token;
    internal int Owner=>_owner;
    internal Transform? NativeChest=>_chest!=null?_chest.transform:null;
    internal Page? NativePageFor(int slot)=>_page;
    internal int IndexOf(Transform transform)
    {
        for(int i=0;i<_items.Length;i++)if(_items[i]!=null&&(transform==_items[i].transform||transform.IsChildOf(_items[i].transform)))return i;
        var button=transform.GetComponentInParent<Button>();
        if(button!=null&&button.IsInteractable())for(int action=80;action<=82;action++)
        {var candidate=NativeActionButton(action);if(candidate!=null&&candidate.Pointer==button.Pointer)return action;}
        return -1;
    }
    private Button? NativeActionButton(int action)=>_page==null?null:action==80?_page._RerollButtonGroup.GetActiveItem():action==81?_page._SkipButtonGroup.GetActiveItem():action==82?_page._BanishButtonGroup.GetActiveItem():null;
    private static bool VisibleControl(GameObject control)
    {
        if(control==null||!control.activeInHierarchy)return false;
        var graphic=control.GetComponentsInChildren<Graphic>(false).FirstOrDefault(g=>g.enabled&&g.color.a>.01f);
        var rect=graphic!=null?graphic.rectTransform:null;
        if(rect==null)return false;
        var corners=new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);rect.GetWorldCorners(corners);
        var canvas=graphic!.canvas;
        var camera=canvas!=null&&canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.worldCamera:null;
        return Vector2.Distance(RectTransformUtility.WorldToScreenPoint(camera,corners[0]),RectTransformUtility.WorldToScreenPoint(camera,corners[2]))>5;
    }
    internal void Suggest(CombatChannel channel,int index,long token)
    {
        if(_owner<0||_owner==channel.LocalSlot||token!=_token||index<0||index>=_labels.Length||index>=8||Time.unscaledTime-_lastSuggestionAt<.4f)return;
        _lastSuggestionAt=Time.unscaledTime;channel.Send(0,ChoiceWire.Suggestion(token,index));
    }
    internal void AcceptSuggestion(int peer,byte[] bytes,CombatChannel channel)
    {
        var selection=ChoiceWire.ReadSuggestion(bytes);
        if(!channel.IsHost||!channel.Peers.Contains(peer))return;
        MarkSuggestion(peer,selection.Token,selection.Action);
    }
    private void ClearSuggestions()
    {
        foreach(var label in _suggestions.Values)if(label!=null)UnityEngine.Object.Destroy(label);
        _suggestions.Clear();_suggestedAt.Clear();
    }
    private void MarkSuggestion(int peer,long token,int index)
    {
        if(peer==_owner||_owner<0||token!=_token||_page==null||index<0||index>=_items.Length||_items[index]==null||!_items[index].IsInteractable())return;
        if(_suggestedAt.TryGetValue(peer,out float at)&&Time.unscaledTime-at<.4f)return;
        _suggestedAt[peer]=Time.unscaledTime;
        if(!_portraits.TryGetValue(peer,out var portrait)||portrait==null)return;
        if(!_suggestions.TryGetValue(peer,out var marker)||marker==null)
        {
            marker=new GameObject("Coop-Suggestion-P"+(peer+1));
            marker.AddComponent<LayoutElement>().ignoreLayout=true;
            var icon=marker.AddComponent<Image>();icon.sprite=portrait;icon.preserveAspect=true;icon.raycastTarget=false;
            var badge=new GameObject("Coop-Suggestion-Number").AddComponent<TextMeshProUGUI>();
            badge.rectTransform.SetParent(marker.transform,false);badge.rectTransform.anchorMin=badge.rectTransform.anchorMax=new Vector2(1,0);
            badge.rectTransform.sizeDelta=new Vector2(24,24);badge.rectTransform.anchoredPosition=new Vector2(-3,8);
            badge.font=_items[index].GetComponentsInChildren<TextMeshProUGUI>(false).FirstOrDefault()?.font??TMP_Settings.defaultFontAsset;
            badge.fontSize=18;badge.fontStyle=FontStyles.Bold;badge.alignment=TextAlignmentOptions.Center;badge.raycastTarget=false;
            badge.color=peer==0?new Color(1,.4f,.35f):peer==1?new Color(.4f,.7f,1):peer==2?new Color(.4f,1,.5f):new Color(1,.8f,.3f);
            badge.text=(peer+1).ToString();_suggestions[peer]=marker;
        }
        var rect=marker.GetComponent<RectTransform>();rect.SetParent(_items[index].transform,false);rect.anchorMin=rect.anchorMax=new Vector2(.5f,0);
        rect.pivot=new Vector2(.5f,0);rect.sizeDelta=new Vector2(46,46);
        // Centre the recommendations actually present on each card. A fixed
        // slot-based position shifts the row when the choosing player is absent.
        foreach(var item in _items)
        {
            if(item==null)continue;
            var row=_suggestions.OrderBy(s=>s.Key).Where(s=>s.Value!=null&&s.Value.transform.parent!=null&&s.Value.transform.parent.Pointer==item.transform.Pointer).Select(s=>s.Value.GetComponent<RectTransform>()).ToArray();
            for(int i=0;i<row.Length;i++)row[i].anchoredPosition=new Vector2((i-(row.Length-1)*.5f)*54,105);
        }
    }
    internal void Submit(CombatChannel channel,int index,long token)
    {
        if(_submitted||token!=_token||_owner!=channel.LocalSlot||!ChoiceWire.IsAction(index)||(index<8&&index>=_labels.Length))return;
        channel.Send(0,ChoiceWire.Selection(token,index));_submitted=true;_submittedAt=Time.unscaledTime;
    }
    internal void GuestInput(CombatChannel channel)
    {
        if(!Application.isFocused)return;
        if(_submitted&&Time.unscaledTime-_submittedAt>2)_submitted=false;
        if(_labels.Length==1&&_labels[0]=="Claim treasure")
        {
            if(Input.GetKeyDown(KeyCode.Q))channel.Send(0,ChoiceWire.Selection(_token,96));
            else if(Input.GetKeyDown(KeyCode.E))channel.Send(0,ChoiceWire.Selection(_token,97));
        }
        if(_owner!=channel.LocalSlot||_labels.Length==0)return;
        if(_labels[0].StartsWith("discovery/",StringComparison.Ordinal))
        {
            if((Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.Space))&&int.TryParse(_labels[0].Substring(10),out int id))Submit(channel,id,_token);
            return;
        }
        if(Input.GetKeyDown(KeyCode.RightArrow)||Input.GetKeyDown(KeyCode.D))_keyboardChoice=(_keyboardChoice+1)%_labels.Length;
        if(Input.GetKeyDown(KeyCode.LeftArrow)||Input.GetKeyDown(KeyCode.A))_keyboardChoice=(_keyboardChoice+_labels.Length-1)%_labels.Length;
        if(Input.GetKeyDown(KeyCode.Return)||Input.GetKeyDown(KeyCode.Space))Submit(channel,_labels[0]=="Open treasure"?90:_labels[0]=="Claim treasure"?91:_keyboardChoice,_token);
        for(int i=0;i<Math.Min(4,_labels.Length);i++)if(Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1+i)))Submit(channel,_labels[0]=="Open treasure"?90:_labels[0]=="Claim treasure"?91:i,_token);
    }
    internal void Acknowledge(BinaryReader r){long token=r.ReadInt64();bool accepted=r.ReadBoolean();if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Invalid choice acknowledgement");if(token==_token&&!accepted)_submitted=false;}
    internal void Forget(int peer)
    {
        _sent.Remove(peer);_suggestedAt.Remove(peer);
        if(_suggestions.TryGetValue(peer,out var label)&&label!=null)UnityEngine.Object.Destroy(label);
        _portraits.Remove(peer);
        _suggestions.Remove(peer);
    }
    internal void Reset(){ClearSuggestions();_portraits.Clear();if(_host==this)_host=null;_found=null;_rescue=null;_page=null;_chest=null;_items=Array.Empty<Item>();_labels=Array.Empty<string>();_signature="";_owner=-1;_sent.Clear();_token=0;_submitted=false;_lastAcceptedToken=-1;}
    internal void TickHost(GM game,CombatChannel channel,Dictionary<int,Game::VampireSurvivors.Objects.Characters.CharacterController> heroes)
    {
        _host=this;
        foreach(var entry in heroes)
            if(!_portraits.ContainsKey(entry.Key)&&entry.Value!=null&&entry.Value._CharacterRenderer!=null&&entry.Value._CharacterRenderer.sprite!=null)
                _portraits[entry.Key]=entry.Value._CharacterRenderer.sprite;
        if(!_portraits.ContainsKey(0)&&game.PlayerOne!=null&&game.PlayerOne._CharacterRenderer!=null&&game.PlayerOne._CharacterRenderer.sprite!=null)
            _portraits[0]=game.PlayerOne._CharacterRenderer.sprite;
        if(!_installed)
        {
            var harmony=new Harmony("local.warhammercoop.choices");
            harmony.Patch(AccessTools.Method(typeof(Item),"OnClick"),prefix:new HarmonyMethod(typeof(CombatChoices).GetMethod(nameof(AllowClick),BindingFlags.Static|BindingFlags.NonPublic)));
            harmony.Patch(AccessTools.Method(typeof(Page),"CanCharacterReceivePass"),prefix:new HarmonyMethod(typeof(CombatChoices).GetMethod(nameof(CanReceivePass),BindingFlags.Static|BindingFlags.NonPublic)));
            foreach(string method in new[]{"OpenTreasure","ClaimTreasure"})harmony.Patch(AccessTools.Method(typeof(Chest),method),prefix:new HarmonyMethod(typeof(CombatChoices).GetMethod(nameof(AllowChest),BindingFlags.Static|BindingFlags.NonPublic)));
            foreach(string method in new[]{"Reroll","Skip","SetBanishMode"})
                harmony.Patch(AccessTools.Method(typeof(Page),method),prefix:new HarmonyMethod(typeof(CombatChoices).GetMethod(nameof(AllowChest),BindingFlags.Static|BindingFlags.NonPublic)));
            foreach(string method in new[]{"AcceptAndCloseItemFound","Discard"})harmony.Patch(AccessTools.Method(typeof(Game::Wilson.UI.WSItemFoundPage),method),prefix:new HarmonyMethod(typeof(CombatChoices),nameof(AllowDiscovery)));
            foreach(string method in new[]{"OnPrimaryConfirm","OnCancel"})harmony.Patch(AccessTools.Method(typeof(Game::Wilson.UI.WSCharacterFoundPage),method),prefix:new HarmonyMethod(typeof(CombatChoices),nameof(AllowDiscovery)));
            harmony.Patch(AccessTools.Method(typeof(Button),"Press"),prefix:new HarmonyMethod(typeof(CombatChoices),nameof(AllowDiscoveryClick)));
            harmony.Patch(AccessTools.Method(typeof(Game::Wilson.CharacterRevealCharacterAnim),"SetSkin"),
                prefix:new HarmonyMethod(typeof(CombatChoices),nameof(BeginRevealSkin)),finalizer:new HarmonyMethod(typeof(CombatChoices),nameof(EndRevealSkin)));
            harmony.Patch(AccessTools.Method(typeof(Game::VampireSurvivors.Graphics.SpriteManager),"GetAnimationFrames",
                new[]{typeof(string),typeof(int),typeof(int),typeof(Vector2),typeof(string),typeof(int),typeof(bool)}),
                postfix:new HarmonyMethod(typeof(CombatChoices),nameof(SupplyMissingRevealFrame)));
            _installed=true;
        }
        var page=NativeMenuIndex.Page<Page>(p=>p._isChoiceSelectionEnabled&&!p._hasSelected);
        int owner=-1;var items=Array.Empty<Item>();string[] labels=Array.Empty<string>();
        if(page!=null)
        {
            owner=0;var active=game.GameSessionData.ActiveCharacter;
            foreach(var hero in heroes)if(active!=null&&hero.Value.Pointer==active.Pointer)owner=hero.Key;
            items=page.GetComponentsInChildren<Item>(false).Where(i=>i.gameObject.activeInHierarchy&&i.IsInteractable()).ToArray();
            labels=items.Select(i=>string.Join("\n",i.GetComponentsInChildren<TextMeshProUGUI>(false).Where(t=>!t.name.StartsWith("Coop-Suggestion-",StringComparison.Ordinal)).Select(t=>t.text).Where(t=>!string.IsNullOrWhiteSpace(t))).Trim()).Select(t=>t.Length>2000?t.Substring(0,2000):t).ToArray();
        }
        var chest=page==null?NativeMenuIndex.Page<Chest>():null;
        if(chest!=null)
        {
            owner=0;var active=chest._currentTreasure?.winningPlayer??game.GameSessionData.ActiveCharacter;
            foreach(var hero in heroes)if(active!=null&&hero.Value.Pointer==active.Pointer)owner=hero.Key;
            labels=!chest._openButtonPressed?new[]{"Open treasure"}:
                !chest._doneButtonPressed&&VisibleControl(chest.DoneButton)?new[]{"Claim treasure"}:Array.Empty<string>();
        }
        _found=chest==null&&page==null?NativeMenuIndex.Page<Game::Wilson.UI.WSItemFoundPage>():null;
        _rescue=chest==null&&page==null&&_found==null?NativeMenuIndex.Page<Game::Wilson.UI.WSCharacterFoundPage>():null;
        if(Discovery!=null)
        {
            var collector=_found!=null?_found._playerWhoFoundIt:_rescue!._currentCharacter;
            owner=0;
            foreach(var pair in heroes)if(collector!=null&&pair.Value.Pointer==collector.Pointer)owner=pair.Key;
            labels=Enumerable.Range(92,4).Where(i=>{var b=DiscoveryButton(i);return b!=null&&b.isActiveAndEnabled&&b.IsInteractable();}).Select(i=>"discovery/"+i).ToArray();
        }
        string signature=owner+":"+(page!=null?page.GetInstanceID():chest!=null?chest.GetInstanceID():Discovery!=null?Discovery.GetInstanceID():0)+":"+(page!=null&&page._isBanishMode)+":"+string.Join("|",labels);
        if(signature!=_signature){ClearSuggestions();_signature=signature;_token++;_page=page;_chest=chest;_items=items;_owner=owner;_labels=labels;Plugin.Logger.LogInfo("Combat choices: owner="+owner+" options="+labels.Length+" chest="+(chest!=null));}
        // Native player-one navigation is disabled during another player's turn.
        // Recommendations still need pointer input without invoking a selection.
        if(_owner>0&&_page!=null&&Application.isFocused&&Input.GetMouseButtonUp(0))
        {
            var graphics=_page.GetComponentsInChildren<Graphic>(false);
            for(int i=graphics.Length-1;i>=0;i--)
            {
                var graphic=graphics[i];int index=IndexOf(graphic.transform);
                if(index<0||index>=_items.Length||!graphic.enabled)continue;
                var canvas=graphic.canvas;
                var camera=canvas!=null&&canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.worldCamera:null;
                if(RectTransformUtility.RectangleContainsScreenPoint(graphic.rectTransform,Input.mousePosition,camera))
                {MarkSuggestion(0,_token,index);break;}
            }
        }
        foreach(int peer in channel.Peers)
        {
            if(_sent.TryGetValue(peer,out long token)&&token==_token)continue;
            using var b=new MemoryStream();using var w=new BinaryWriter(b);w.Write((byte)5);w.Write(_token);w.Write(_owner);
            w.Write(labels.Length);foreach(string label in labels)w.Write(label);
            channel.Send(peer,b.ToArray());_sent[peer]=_token;
        }
    }
    private static bool AllowClick(Item __instance)
    {
        if(_host!=null&&!_host._applying&&!Application.isFocused)return false;
        if(_host==null||_host._owner<=0||_host._applying)return true;
        int index=Array.FindIndex(_host._items,i=>i.Pointer==__instance.Pointer);
        if(index<0)return true;
        _host.MarkSuggestion(0,_host._token,index);return false;
    }
    private static Game::VampireSurvivors.Data.Characters.CharacterData? _revealSkin;
    private static void BeginRevealSkin(Game::VampireSurvivors.Data.Characters.CharacterData skinData)
    {if(_host!=null)_revealSkin=skinData;}
    private static void EndRevealSkin(Game::Wilson.CharacterRevealCharacterAnim __instance)
    {
        if(_revealSkin!=null)
        {
            // An empty Unity Image renders its vertex colour as a solid rectangle.
            if(__instance.charImage!=null)__instance.charImage.enabled=__instance.charImage.sprite!=null;
            if(__instance.charSilhouette!=null)__instance.charSilhouette.enabled=__instance.charSilhouette.sprite!=null;
        }
        _revealSkin=null;
    }
    private static void SupplyMissingRevealFrame(Il2CppSystem.Collections.Generic.List<Sprite> __result)
    {
        var skin=_revealSkin;
        if(skin==null||__result==null||__result.Count!=0)return;
        Sprite? frame=null;
        if(!string.IsNullOrEmpty(skin.charSelFrame)&&!string.IsNullOrEmpty(skin.charSelTexture))
            frame=Game::VampireSurvivors.Graphics.SpriteManager.GetSprite(skin.charSelFrame,skin.charSelTexture);
        if(frame==null&&!string.IsNullOrEmpty(skin.spriteName))
            frame=Game::VampireSurvivors.Graphics.SpriteManager.GetSprite(skin.spriteName,skin.textureName);
        if(frame==null)
        {
            string prefix=(skin.spriteName??"").Replace(".png","");
            var sprites=Resources.FindObjectsOfTypeAll<Sprite>();
            if(prefix.Length!=0)frame=sprites.FirstOrDefault(s=>s!=null&&s.name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase));
            if(frame==null)frame=sprites.FirstOrDefault(s=>s!=null&&s.name=="Icon_Rescue");
        }
        // Native SetSkin always indexes the first frame, even for an empty atlas.
        // A missing cosmetic frame must still let the native rescue sequence run.
        __result.Add(frame);
    }
    private static bool AllowDiscoveryClick(Button __instance)=>AllowDiscovery()||!__instance.transform.IsChildOf(_host!.Discovery);
    private static bool AllowDiscovery()=>_host==null||_host.Discovery==null||_host._owner<=0||_host._applying;
    private static bool AllowChest()=>_host==null||_host._applying||Application.isFocused&&_host._owner<=0;
    private static bool CanReceivePass(Game::VampireSurvivors.Objects.Characters.CharacterController chara,ref bool __result)
    {
        if(_host==null)return true;
        // Network players choose for their own inventories. Native local-co-op
        // passing assumes a local input device and an inventory UI for every slot.
        __result=false;return false;
    }
    internal void AcceptSelection(int peer,byte[] bytes,CombatChannel channel)
    {
        var selection=ChoiceWire.ReadSelection(bytes);
        long token=selection.Token;int index=selection.Action;
        bool accepted=false;
        if(index==96||index==97)
        {
            var panel=_chest?.InfoPanel;
            if(token==_token&&panel!=null&&panel._PaginationGroup.activeInHierarchy&&_chest!._openButtonPressed&&!_chest._doneButtonPressed)
            {
                var b=index==96?panel._PreviousButton:panel._NextButton;
                if(b!=null&&b.isActiveAndEnabled&&b.IsInteractable())b.onClick.Invoke();
            }
            return;
        }
        try
        {
            if(peer!=_owner||token!=_token)return;
            if(token==_lastAcceptedToken){accepted=true;return;}
            _applying=true;
            if(Discovery!=null){var b=DiscoveryButton(index);if(b!=null&&b.isActiveAndEnabled&&b.IsInteractable()){if(_rescue!=null)_rescue._charAnimation.TryToAdvance();else b.onClick.Invoke();accepted=true;}}
            else if(_chest!=null)
            {
                if(index==90&&!_chest._openButtonPressed&&_chest.OpenButton.activeInHierarchy){_chest.OpenTreasure();accepted=true;}
                else if(index==91&&_chest._openButtonPressed&&!_chest._doneButtonPressed&&VisibleControl(_chest.DoneButton)){_chest.ClaimTreasure();accepted=true;}
            }
            else if(index>=80&&index<=82&&_page!=null&&_page._isChoiceSelectionEnabled&&!_page._hasSelected)
            {
                var button=NativeActionButton(index);
                if(button!=null&&button.gameObject.activeInHierarchy&&button.IsInteractable())
                {button.onClick.Invoke();accepted=true;_signature="";}
            }
            else if(index>=0&&index<_items.Length&&_page!=null&&_page._isChoiceSelectionEnabled&&!_page._hasSelected)
            {var item=_items[index];if(item!=null&&item.IsInteractable()){item.OnClick();accepted=true;}}
            if(accepted){_lastAcceptedToken=token;Plugin.Logger.LogInfo("Remote choice accepted: slot="+peer+" option="+index+" token="+token);}
        }
        finally
        {
            _applying=false;using var b=new MemoryStream();using var w=new BinaryWriter(b);w.Write((byte)11);w.Write(token);w.Write(accepted);channel.Send(peer,b.ToArray());
            if(!accepted)_sent.Remove(peer);
        }
    }
    internal void Receive(BinaryReader r)
    {
        long token=r.ReadInt64();int owner=r.ReadInt32(),count=r.ReadInt32();
        if(owner< -1||owner>3||count<0||count>8)throw new InvalidDataException("Invalid upgrade offer");
        var labels=new string[count];for(int i=0;i<count;i++){labels[i]=r.ReadString();if(labels[i].Length>2000)throw new InvalidDataException("Upgrade label too long");}
        if(token!=_token){_submitted=false;_keyboardChoice=0;}_token=token;_owner=owner;_labels=labels;
    }
}
