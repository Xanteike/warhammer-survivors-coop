using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace WarhammerCoop;
// Screen-space markers use authoritative player positions on both host and
// guest. They do not depend on native local-multiplayer ghost UI or shaders.
internal sealed class RevivalOverlay
{
    private Canvas? _canvas;
    private Sprite? _ring;
    private TMP_FontAsset? _font;
    private readonly Dictionary<int,Marker> _markers=new();
    private sealed class Marker
    {
        internal RectTransform Root=null!;
        internal TMP_Text Label=null!,Key=null!,Arrow=null!;
        internal Image Progress=null!,Track=null!;
    }
    internal void Update(List<PlayerState> players,int localSlot,Camera? camera)
    {
        if(camera==null){Hide();return;}
        var own=players.FirstOrDefault(p=>p.Slot==localSlot);
        var fallen=players.Where(p=>p.Dead&&p.Slot!=localSlot).ToList();
        if(fallen.Count==0){Hide();return;}
        Ensure();_canvas!.enabled=true;float scale=Math.Max(.7f,Screen.height/1080f);
        var live=new HashSet<int>();
        foreach(var player in fallen)
        {
            live.Add(player.Slot);
            if(!_markers.TryGetValue(player.Slot,out var marker))_markers[player.Slot]=marker=Create(player.Slot);
            marker.Root.gameObject.SetActive(true);
            // The native camera renders into a low-resolution pixel-art target.
            // Viewport coordinates survive its final upscale to the window.
            var viewport=camera.WorldToViewportPoint(new Vector3(player.X,player.Y+.27f,0));
            var screen=new Vector3(viewport.x*Screen.width,viewport.y*Screen.height,viewport.z);
            float margin=120*scale;bool off=screen.z<0||screen.x<margin||screen.x>Screen.width-margin||screen.y<margin||screen.y>Screen.height-margin;
            var direction=new Vector2(screen.x-Screen.width*.5f,screen.y-Screen.height*.5f);
            if(screen.z<0)direction=-direction;
            Vector2 point;
            if(off)
            {
                float fraction=Math.Min((Screen.width*.5f-margin)/Math.Max(.001f,Math.Abs(direction.x)),(Screen.height*.5f-margin)/Math.Max(.001f,Math.Abs(direction.y)));
                point=new Vector2(Screen.width*.5f,Screen.height*.5f)+direction*fraction;
            }
            else point=new Vector2(screen.x,screen.y);
            marker.Root.anchoredPosition=point;marker.Root.localScale=Vector3.one*scale;
            bool near=!own.Dead&&!off&&(player.X-own.X)*(player.X-own.X)+(player.Y-own.Y)*(player.Y-own.Y)<=1.5625f;
            marker.Label.text="+  P"+(player.Slot+1);
            marker.Label.color=near?new Color(1,.87f,.35f):new Color(1,.38f,.28f);
            marker.Key.gameObject.SetActive(near);marker.Progress.gameObject.SetActive(near);marker.Track.gameObject.SetActive(near);
            marker.Key.color=new Color(1,.9f,.4f,Input.GetKey(KeyCode.E)?1:.78f+.22f*Mathf.Sin(Time.unscaledTime*5));
            marker.Progress.fillAmount=Mathf.Clamp01(player.ReviveProgress);
            marker.Arrow.gameObject.SetActive(off);
            marker.Arrow.rectTransform.localRotation=Quaternion.Euler(0,0,Mathf.Atan2(direction.y,direction.x)*Mathf.Rad2Deg-90);
        }
        foreach(var pair in _markers)if(!live.Contains(pair.Key))pair.Value.Root.gameObject.SetActive(false);
    }
    private void Ensure()
    {
        if(_canvas!=null)return;
        var obj=new GameObject("Coop-Ally-Revival-Markers");Object.DontDestroyOnLoad(obj);
        _canvas=obj.AddComponent<Canvas>();_canvas.renderMode=RenderMode.ScreenSpaceOverlay;_canvas.sortingOrder=31000;
        _font=TMP_Settings.defaultFontAsset??Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault(f=>f!=null);
        var texture=new Texture2D(64,64,TextureFormat.RGBA32,false);texture.filterMode=FilterMode.Point;
        var pixels=new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color32>(64*64);
        for(int y=0;y<64;y++)for(int x=0;x<64;x++)
        {float radius=Mathf.Sqrt((x-31.5f)*(x-31.5f)+(y-31.5f)*(y-31.5f));pixels[y*64+x]=new Color32(255,255,255,(byte)(radius>=24&&radius<=30?255:0));}
        texture.SetPixels32(pixels);texture.Apply(false,false);
        _ring=Sprite.Create(texture,new Rect(0,0,64,64),new Vector2(.5f,.5f));
    }
    private Marker Create(int slot)
    {
        var root=new GameObject("Ally-"+slot).AddComponent<RectTransform>();root.SetParent(_canvas!.transform,false);
        root.anchorMin=root.anchorMax=root.pivot=Vector2.zero;root.sizeDelta=Vector2.zero;
        var label=Label(root,"Marker",new Vector2(0,18),new Vector2(110,36),24);
        var key=Label(root,"Revive-Key-E",new Vector2(0,58),new Vector2(44,42),30);key.text="E";key.fontStyle=FontStyles.Bold;
        var arrow=Label(root,"Direction",new Vector2(0,49),new Vector2(42,32),32);arrow.text="^";arrow.color=new Color(1,.4f,.25f);
        Image Ring(string name,Color color)
        {
            var image=new GameObject(name).AddComponent<Image>();image.rectTransform.SetParent(root,false);
            image.rectTransform.anchorMin=image.rectTransform.anchorMax=Vector2.zero;
            image.rectTransform.anchoredPosition=new Vector2(0,103);image.rectTransform.sizeDelta=new Vector2(45,45);
            image.sprite=_ring;image.color=color;image.raycastTarget=false;return image;
        }
        var track=Ring("Hold-Track",new Color(.12f,.12f,.1f,.9f));var progress=Ring("Hold-Progress",new Color(1,.87f,.3f));
        progress.type=Image.Type.Filled;progress.fillMethod=Image.FillMethod.Radial360;progress.fillOrigin=2;progress.fillClockwise=true;
        return new Marker{Root=root,Label=label,Key=key,Arrow=arrow,Track=track,Progress=progress};
    }
    private TMP_Text Label(RectTransform parent,string name,Vector2 position,Vector2 size,float fontSize)
    {
        var label=new GameObject(name).AddComponent<TextMeshProUGUI>();label.rectTransform.SetParent(parent,false);
        label.rectTransform.anchorMin=label.rectTransform.anchorMax=Vector2.zero;label.rectTransform.anchoredPosition=position;label.rectTransform.sizeDelta=size;
        label.font=_font;label.fontSize=fontSize;label.alignment=TextAlignmentOptions.Center;label.raycastTarget=false;label.enableWordWrapping=false;
        return label;
    }
    private void Hide(){if(_canvas!=null)_canvas.enabled=false;}
    internal void Clear()
    {
        if(_canvas!=null)Object.Destroy(_canvas.gameObject);_canvas=null;_markers.Clear();
        if(_ring!=null){var texture=_ring.texture;Object.Destroy(_ring);Object.Destroy(texture);}_ring=null;
    }
}
