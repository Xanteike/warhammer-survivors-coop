extern alias Game;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
namespace WarhammerCoop;
internal sealed partial class NativeHud
{
    private readonly Dictionary<int,Sprite> _textureSprites=new();
    private readonly Dictionary<int,Material> _effectMaterials=new();
    private readonly Dictionary<int,Motion> _motion=new();
    private readonly Dictionary<int,(Vector4 From,Vector4 To,float At)> _uvMotion=new();
    private readonly Dictionary<int,ParticleSystem> _particles=new();
    private readonly Dictionary<int,HudParticle> _particleStates=new();
    // Keep the native coin emitter's trajectories, and draw its atlas frames with SpriteRenderer.
    // On the guest effects camera the particle shader can otherwise sample Unity's white texture.
    private sealed class CoinBurst
    {
        internal readonly List<SpriteRenderer> Renderers=new();
        internal readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ParticleSystem.Particle> Buffer=new(256);
    }
    private readonly Dictionary<int,CoinBurst> _coinBursts=new();
    private void DrawCoinBursts(Dictionary<int,Sprite> assets)
    {
        foreach(var pair in _coinBursts)
        {
            var p=_particles[pair.Key];
            var state=_particleStates[pair.Key];
            if(p==null||state.Sprites.Length==0)continue;
            var burst=pair.Value;
            int count=p.GetParticles(burst.Buffer);
            var main=p.main;
            var space=main.simulationSpace;
            var transform=p.transform;
            for(int i=0;i<count;i++)
            {
                if(i==burst.Renderers.Count)
                {
                    var obj=new GameObject("Coop-Chest-Coin");obj.layer=29;
                    obj.transform.SetParent(transform,false);
                    burst.Renderers.Add(obj.AddComponent<SpriteRenderer>());
                }
                var draw=burst.Renderers[i];var particle=burst.Buffer[i];
                float age=Math.Max(0,particle.startLifetime-particle.remainingLifetime);
                int index=(int)(age*16)%state.Sprites.Length;
                if(!assets.TryGetValue(state.Sprites[index],out var sprite)||sprite==null){draw.enabled=false;continue;}
                draw.sprite=sprite;draw.enabled=true;
                var t=draw.transform;
                if(space==ParticleSystemSimulationSpace.World)t.position=particle.position;
                else if(space==ParticleSystemSimulationSpace.Custom&&main.customSimulationSpace!=null)t.position=main.customSimulationSpace.TransformPoint(particle.position);
                else t.localPosition=particle.position;

                float size=particle.GetCurrentSize(p)*sprite.pixelsPerUnit/Math.Max(1f,Math.Max(sprite.rect.width,sprite.rect.height));
                t.localScale=Vector3.one*size;
            }
            for(int i=count;i<burst.Renderers.Count;i++)burst.Renderers[i].enabled=false;
        }
    }
    private HudFrame? _effectsFrame;
    private float _effectsReceivedAt;
    private Camera? _effectsCamera;
    private GameObject? _effectsRoot;
    private RenderTexture? _effectsTexture;
    private RawImage? _effectsImage;
    private sealed class Motion
    {
        internal Vector2 From,To,FromSize,ToSize;
        internal float FromAngle,ToAngle,At;
        internal Color FromColor,ToColor;
    }
    private int TextureAsset(Texture? texture,Func<Sprite,int> asset)
    {
        var source=texture!=null?texture.TryCast<Texture2D>():null;if(source==null)return 0;
        int id=source.GetInstanceID();
        if(!_textureSprites.TryGetValue(id,out var sprite)||sprite==null)
        {
            sprite=Sprite.Create(source,new Rect(0,0,source.width,source.height),new Vector2(.5f,.5f),100);
            sprite.name=GuestSpriteLibrary.TexturePrefix+source.name;_textureSprites[id]=sprite;
        }
        return asset(sprite);
    }
    private int CaptureMaterial(Material? material,HudFrame f,Func<Sprite,int> asset)
    {
        if(material==null||material.shader==null||material.shader.name=="UI/Default")return 0;
        int id=material.GetInstanceID();if(f.Materials.Any(m=>m.Id==id))return id;
        var m=new HudMaterial{Id=id,Name=material.name,Shader=material.shader.name};
        var shader=material.shader;
        for(int i=0;i<shader.GetPropertyCount()&&m.Properties.Count<128;i++)
        {
            string name=shader.GetPropertyName(i);var type=shader.GetPropertyType(i);
            var p=new HudProperty{Name=name};
            if(type==ShaderPropertyType.Float||type==ShaderPropertyType.Range||type==ShaderPropertyType.Int)
            {p.Kind=0;p.X=material.GetFloat(name);}
            else if(type==ShaderPropertyType.Color)
            {p.Kind=1;var c=material.GetColor(name);p.X=c.r;p.Y=c.g;p.Z=c.b;p.W=c.a;}
            else if(type==ShaderPropertyType.Vector)
            {p.Kind=2;var v=material.GetVector(name);p.X=v.x;p.Y=v.y;p.Z=v.z;p.W=v.w;}
            else if(type==ShaderPropertyType.Texture)
            {
                int texture=TextureAsset(material.GetTexture(name),asset);
                if(texture>0&&m.Properties.Count<127)m.Properties.Add(new HudProperty{Name=name,Kind=4,Asset=texture});
                p.Kind=3;var offset=material.GetTextureOffset(name);var scale=material.GetTextureScale(name);p.X=offset.x;p.Y=offset.y;p.Z=scale.x;p.W=scale.y;
            }
            else continue;
            if(new[]{p.X,p.Y,p.Z,p.W}.All(v=>float.IsFinite(v)&&Math.Abs(v)<=1000000))m.Properties.Add(p);
        }
        f.Materials.Add(m);return id;
    }
    private static void CaptureAnimation(Graphic graphic,HudElement e,Func<Sprite,int> asset)
    {
        var a=graphic.GetComponent<Game::VampireSurvivors.UI.UISpriteAnimation>();
        if(a==null||!a.enabled||a.sprites==null||a.sprites.Count<2||a.sprites.Count>256||a.FPS<1||a.FPS>240)return;
        var frames=new List<int>();foreach(var sprite in a.sprites)if(sprite!=null)frames.Add(asset(sprite));
        e.AnimationFrames=frames.ToArray();
        e.AnimationFps=a.FPS;e.AnimationIndex=Math.Max(0,a._index);
        e.AnimationPlaying=!a.IsPaused&&(!a.PlayManually||a._isPlayingManually);
        e.AnimationLoop=!a._FreezeOnLastFrame&&!a._hideWhenDone;
    }
    private void ApplyMaterial(Graphic graphic,int id,HudFrame frame)
    {
        if(id==0){graphic.material=null;return;}
        var material=ResolveMaterial(id,frame);if(material==null)return;
        if(graphic.material==null||graphic.material.Pointer!=material.Pointer)graphic.material=material;
    }
    private Material? ResolveMaterial(int id,HudFrame frame)
    {
        if(!_effectMaterials.TryGetValue(id,out var material)||material==null)
        {
            var recipe=frame.Materials.FirstOrDefault(m=>m.Id==id);if(recipe==null)return null;
            var source=GuestVisualAssets.FindMaterial(recipe.Name,recipe.Shader);
            var shader=source!=null?source.shader:Shader.Find(recipe.Shader);if(shader==null||!shader.isSupported||shader.name=="Hidden/InternalErrorShader")return null;
            material=source!=null?new Material(source):new Material(shader);_effectMaterials[id]=material;
        }
        return material;
    }
    private void SetGeometry(Graphic g,HudElement e,Vector2 position,float parentAngle)
    {
        var rect=g.rectTransform;float angle=e.Angle-parentAngle;var color=Unpack(e.Color);
        if(e.Tween&&_effectsFrame!=null&&_effectsFrame.Elements.Any(old=>old.Id==e.Id))
        {
            _motion[e.Id]=new Motion{From=rect.anchoredPosition,To=position,FromSize=rect.sizeDelta,ToSize=new Vector2(e.W,e.H),
                FromAngle=rect.localEulerAngles.z,ToAngle=angle,FromColor=g.color,ToColor=color,At=Time.unscaledTime};
        }
        else{rect.anchoredPosition=position;rect.sizeDelta=new Vector2(e.W,e.H);rect.localRotation=Quaternion.Euler(0,0,angle);g.color=color;_motion.Remove(e.Id);}
    }
    private HudFrame? _materialFrame;
    private int _materialAssetCount;
    private void UpdateMaterials(HudFrame f,Dictionary<int,Sprite> assets)
    {
        foreach(var recipe in f.Materials)
        {
            var material=ResolveMaterial(recipe.Id,f);if(material==null)continue;
            foreach(var p in recipe.Properties)
            {
                if(!material.HasProperty(p.Name))continue;
                if(p.Kind==0)material.SetFloat(p.Name,p.X);
                else if(p.Kind==1)material.SetColor(p.Name,new Color(p.X,p.Y,p.Z,p.W));
                else if(p.Kind==2)material.SetVector(p.Name,new Vector4(p.X,p.Y,p.Z,p.W));
                else if(p.Kind==3){material.SetTextureOffset(p.Name,new Vector2(p.X,p.Y));material.SetTextureScale(p.Name,new Vector2(p.Z,p.W));}
                else if(p.Kind==4&&assets.TryGetValue(p.Asset,out var texture))material.SetTexture(p.Name,texture.texture);
            }
        }
    }
    internal void Tick(Dictionary<int,Sprite> assets)
    {
        var f=_effectsFrame;if(f==null||_canvas==null||!_canvas.enabled)return;
        float age=Math.Max(0,Time.unscaledTime-_effectsReceivedAt);
        foreach(var pair in _motion)
        {
            if(!_graphics.TryGetValue(pair.Key,out var g)||g==null)continue;
            var m=pair.Value;float t=Mathf.Clamp01((Time.unscaledTime-m.At)/.18f);
            var rect=g.rectTransform;rect.anchoredPosition=Vector2.LerpUnclamped(m.From,m.To,t);rect.sizeDelta=Vector2.LerpUnclamped(m.FromSize,m.ToSize,t);
            rect.localRotation=Quaternion.Euler(0,0,Mathf.LerpAngle(m.FromAngle,m.ToAngle,t));g.color=Color.LerpUnclamped(m.FromColor,m.ToColor,t);
        }
        bool refresh=_materialFrame!=f||_materialAssetCount!=assets.Count;
        if(refresh)
        {
            _materialFrame=f;_materialAssetCount=assets.Count;
            UpdateMaterials(f,assets);
        }
        foreach(var e in f.Elements)
        {
            if(!refresh&&!e.AnimationPlaying&&(e.Kind!=2||!_uvMotion.ContainsKey(e.Id)))continue;
            if(!_graphics.TryGetValue(e.Id,out var g)||g==null)continue;
            if(e.Material!=0&&!_effectMaterials.ContainsKey(e.Material))ApplyMaterial(g,e.Material,f);
            // Never replace a missing procedural shader with an opaque white quad.
            if(e.Material!=0&&!_effectMaterials.ContainsKey(e.Material)){g.enabled=false;continue;}
            g.enabled=true;
            if(e.Kind==0)
            {
                var image=g.Cast<Image>();int id=e.Asset;
                if(e.AnimationPlaying&&e.AnimationFrames.Length>0)
                {
                    int index=e.AnimationIndex+(int)(age*e.AnimationFps);
                    index=e.AnimationLoop?index%e.AnimationFrames.Length:Math.Min(index,e.AnimationFrames.Length-1);
                    id=e.AnimationFrames[index];
                }
                image.sprite=id>0&&assets.TryGetValue(id,out var sprite)?sprite:null;
                image.enabled=id==0||image.sprite!=null;
            }
            else if(e.Kind==2&&_uvMotion.TryGetValue(e.Id,out var uv))
            {
                var raw=g.Cast<RawImage>();raw.texture=e.Asset>0&&assets.TryGetValue(e.Asset,out var sprite)?sprite.texture:null;
                raw.enabled=raw.texture!=null||e.Material!=0;
                var v=Vector4.LerpUnclamped(uv.From,uv.To,Mathf.Clamp01((Time.unscaledTime-uv.At)/.18f));
                raw.uvRect=new Rect(v.x,v.y,v.z,v.w);
            }
        }
        // Resources may finish loading after the first network UI frame.
        if(f.Particles.Count>0&&GuestVisualAssets.Ready&&_particleFrame!=f)ApplyParticles(f);
        DrawCoinBursts(assets);
        if(_effectsImage!=null)
        {
            var chest=f.Elements.FirstOrDefault(e=>f.Materials.Any(m=>m.Id==e.Material&&m.Shader=="Wilson/S_WS_BaseSpriteShader"));
            if(chest!=null&&_graphics.TryGetValue(chest.Id,out var graphic))_effectsImage.transform.SetSiblingIndex(graphic.transform.GetSiblingIndex());
        }
    }
    private void CaptureParticles(Transform root,HudFrame frame,Func<Sprite,int> asset)
    {
        foreach(var p in root.GetComponentsInChildren<ParticleSystem>(false))
        {
            if(p==null||!p.isPlaying||!p.gameObject.activeInHierarchy||frame.Particles.Count>=64)continue;
            var canvas=p.GetComponentInParent<Canvas>();var camera=canvas!=null&&canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.worldCamera:Camera.main;
            if(camera==null)continue;
            var position=p.transform.position;var center=camera.WorldToScreenPoint(position);
            float factor=Vector2.Distance(center,camera.WorldToScreenPoint(position+Vector3.up));
            var scale=p.transform.lossyScale;
            var state=new HudParticle{Id=p.GetInstanceID(),Path=GuestVisualAssets.Path(p.transform),Seed=p.randomSeed,
                X=center.x,Y=center.y,Sx=scale.x*factor,Sy=scale.y*factor,Angle=p.transform.eulerAngles.z,Time=p.time};
            var renderer=p.GetComponent<ParticleSystemRenderer>();if(renderer!=null)state.Material=CaptureMaterial(renderer.sharedMaterial,frame,asset);
            var sheet=p.textureSheetAnimation;var sprites=new List<int>();
            for(int i=0;i<sheet.spriteCount&&i<256;i++){var sprite=sheet.GetSprite(i);if(sprite!=null)sprites.Add(asset(sprite));}
            state.Sprites=sprites.ToArray();frame.Particles.Add(state);
#if COOP_TEST
            if(_backdropsLogged.Add("particle:"+state.Id))Plugin.Logger.LogInfo("Chest particles: "+state.Path+" material="+(renderer!=null&&renderer.sharedMaterial!=null?renderer.sharedMaterial.name:"none")+" sprites="+state.Sprites.Length);
#endif
        }
    }
    private HudFrame? _particleFrame;
    private void ApplyParticles(HudFrame frame)
    {
        if(!GuestVisualAssets.Ready)return;
        _particleFrame=frame;
        var live=new HashSet<int>();
        foreach(var state in frame.Particles)
        {
            live.Add(state.Id);
            if(!_particles.TryGetValue(state.Id,out var p)||p==null)
            {
                var template=GuestVisualAssets.FindParticle(state.Path);if(template==null)continue;
                EnsureEffectsCamera(frame);
                var obj=Object.Instantiate(template.gameObject,_effectsRoot!.transform,false);
                // These copies are visual only; no native UI scripts may award loot.
                foreach(var script in obj.GetComponentsInChildren<MonoBehaviour>(true))Object.DestroyImmediate(script);
                foreach(var t in obj.GetComponentsInChildren<Transform>(true))t.gameObject.layer=29;
                obj.transform.SetParent(null,false);Object.DontDestroyOnLoad(obj);
                obj.transform.position=new Vector3(state.X,state.Y,0);obj.transform.rotation=Quaternion.Euler(0,0,state.Angle);
                obj.transform.localScale=new Vector3(state.Sx,state.Sy,Math.Max(Math.Abs(state.Sx),Math.Abs(state.Sy)));
                obj.SetActive(true);p=obj.GetComponent<ParticleSystem>();_particles[state.Id]=p;
                if(state.Path.Contains("/Coins_Rarity_",StringComparison.Ordinal)&&state.Sprites.Length>0)
                {
                    p.GetComponent<ParticleSystemRenderer>().enabled=false;
                    var main=p.main;main.cullingMode=ParticleSystemCullingMode.AlwaysSimulate;
                    _coinBursts[state.Id]=new CoinBurst();
                }
                p.useAutoRandomSeed=false;p.randomSeed=state.Seed;
                foreach(var child in obj.GetComponentsInChildren<ParticleSystem>(true))if(child.Pointer!=p.Pointer)child.gameObject.SetActive(false);
                p.Simulate(state.Time,false,true,true);p.Play(false);
            }
            else if(_particleStates.TryGetValue(state.Id,out var old)&&(state.Seed!=old.Seed||state.Time+.2f<old.Time))
            {p.randomSeed=state.Seed;p.Simulate(state.Time,false,true,true);p.Play(false);}
            // The identical local prefab owns its renderer, keywords, texture sheet and material.
            // Replacing it with a generic shader copy breaks packed particle sprites.
            // The matching local prefab already owns its authored texture sheet.
            // Leave that native module intact while the particle jobs are running.
            p.transform.position=new Vector3(state.X,state.Y,0);p.transform.rotation=Quaternion.Euler(0,0,state.Angle);
            p.transform.localScale=new Vector3(state.Sx,state.Sy,Math.Max(Math.Abs(state.Sx),Math.Abs(state.Sy)));
            _particleStates[state.Id]=state;
        }
        foreach(int id in _particles.Keys.Where(id=>!live.Contains(id)).ToArray())
        {if(_particles[id]!=null)Object.Destroy(_particles[id].gameObject);_particles.Remove(id);_particleStates.Remove(id);_coinBursts.Remove(id);}
        if(_effectsCamera!=null)_effectsCamera.enabled=_particles.Count>0;
        if(_effectsImage!=null)_effectsImage.enabled=_particles.Count>0;
    }
    private void EnsureEffectsCamera(HudFrame frame)
    {
        if(_effectsRoot==null){_effectsRoot=new GameObject("Coop-Native-UI-Particles");Object.DontDestroyOnLoad(_effectsRoot);_effectsRoot.SetActive(false);}
        if(_effectsCamera==null)
        {
            var obj=new GameObject("Coop-Native-UI-Effects-Camera");Object.DontDestroyOnLoad(obj);_effectsCamera=obj.AddComponent<Camera>();
            _effectsCamera.orthographic=true;_effectsCamera.cullingMask=1<<29;_effectsCamera.depth=101;
            _effectsCamera.clearFlags=CameraClearFlags.SolidColor;_effectsCamera.backgroundColor=Color.clear;
            _effectsCamera.nearClipPlane=.1f;_effectsCamera.farClipPlane=2000;
        }
        if(_effectsTexture==null||_effectsTexture.width!=(int)frame.Width||_effectsTexture.height!=(int)frame.Height)
        {
            if(_effectsTexture!=null){_effectsTexture.Release();Object.Destroy(_effectsTexture);}
            _effectsTexture=new RenderTexture((int)frame.Width,(int)frame.Height,24,RenderTextureFormat.ARGB32);
            _effectsTexture.Create();_effectsCamera.targetTexture=_effectsTexture;
        }
        if(_effectsImage==null)
        {
            EnsureCanvas();var obj=new GameObject("Coop-Native-Particle-Layer");
            var rect=obj.AddComponent<RectTransform>();rect.SetParent(_root,false);
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;
            _effectsImage=obj.AddComponent<RawImage>();_effectsImage.raycastTarget=false;
        }
        _effectsImage.texture=_effectsTexture;_effectsImage.enabled=true;_effectsImage.transform.SetAsFirstSibling();
        _effectsCamera.orthographicSize=frame.Height/2;_effectsCamera.transform.position=new Vector3(frame.Width/2,frame.Height/2,-1000);_effectsCamera.enabled=true;
        // The inactive parent only stages clones before native scripts are stripped.
    }
    private void HideEffects()
    {
        if(_effectsCamera!=null)_effectsCamera.enabled=false;
        if(_effectsImage!=null)_effectsImage.enabled=false;
        foreach(var p in _particles.Values)if(p!=null)Object.Destroy(p.gameObject);
        _particles.Clear();_particleStates.Clear();_coinBursts.Clear();
        _effectsFrame=null;_particleFrame=null;_motion.Clear();_uvMotion.Clear();
    }
    private void ClearEffects()
    {
        HideEffects();
        foreach(var m in _effectMaterials.Values)if(m!=null)Object.Destroy(m);_effectMaterials.Clear();
        foreach(var sprite in _textureSprites.Values)if(sprite!=null)Object.Destroy(sprite);_textureSprites.Clear();
        foreach(var p in _particles.Values)if(p!=null)Object.Destroy(p.gameObject);_particles.Clear();_particleStates.Clear();_coinBursts.Clear();
        if(_effectsRoot!=null)Object.Destroy(_effectsRoot);_effectsRoot=null;
        if(_effectsCamera!=null)Object.Destroy(_effectsCamera.gameObject);_effectsCamera=null;
        if(_effectsTexture!=null){_effectsTexture.Release();Object.Destroy(_effectsTexture);}_effectsTexture=null;
        if(_effectsImage!=null)Object.Destroy(_effectsImage.gameObject);_effectsImage=null;
    }
}
