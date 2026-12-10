extern alias Game;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace WarhammerCoop;
public sealed partial class GameplayRuntime
{
    private readonly record struct Impact(int Renderer,Vector2 Point,float Damage,bool Player,bool Dead);
    private readonly List<Impact> _impacts=new();
    private readonly Dictionary<int,float> _heroHitHp=new();
    private readonly List<(Impact Hit,float At)> _shownHits=new();
    private Material? _flashMaterial;

    private bool SendingCombat=>_channel?.IsHost==true&&_runActive;
    private static void InstallBattleFeedback()
    {
        new Harmony("local.warhammercoop.weaponvoices").Patch(AccessTools.Method(typeof(DarkTonic.MasterAudio.SoundGroupVariation),"FinishSetupToPlay"),postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(VoiceStarted)));
    }
    private void PublishFeedback(int[] peers)
    {
        CaptureAudio(peers);

        foreach(var hero in _heroes.Values.Append(_hostHero!)){
            if(hero==null||hero._CharacterRenderer==null)continue;int id=hero._CharacterRenderer.GetInstanceID();
            if(_heroHitHp.TryGetValue(id,out var before)&&hero.CurrentHp<before&&_impacts.Count<128)
                _impacts.Add(new Impact(id,hero.transform.position,before-hero.CurrentHp,true,false));
            _heroHitHp[id]=hero.CurrentHp;
        }
        if(_impacts.Count==0)return;
        foreach(int peer in peers){
            using var b=new MemoryStream();using var w=new BinaryWriter(b);
            w.Write((byte)22);w.Write(_scene);w.Write(_tick);

            w.Write((byte)_impacts.Count);foreach(var hit in _impacts){w.Write(hit.Renderer);w.Write(hit.Point.x);w.Write(hit.Point.y);w.Write(hit.Damage);w.Write(hit.Player);w.Write(hit.Dead);
            }
            _channel!.Send(peer,b.ToArray());
        }
        _impacts.Clear();
    }
    private void ReceiveFeedback(BinaryReader r)
    {
        long scene=r.ReadInt64();if(scene<=_endedScene||scene<_scene)return;

        long tick=r.ReadInt64();if(_frame!=null&&_frame.Scene==scene&&tick+12<_frame.Tick)return;
        int count=r.ReadByte();if(count>128)throw new InvalidDataException("Impact count");
        for(int i=0;i<count;i++){
            var hit=new Impact(r.ReadInt32(),new Vector2(r.ReadSingle(),r.ReadSingle()),r.ReadSingle(),r.ReadBoolean(),r.ReadBoolean());
            if(!float.IsFinite(hit.Point.x)||!float.IsFinite(hit.Point.y)||!float.IsFinite(hit.Damage)||hit.Damage<0)throw new InvalidDataException("Impact");
            RenderState pose=default;
            if(hit.Dead){
                pose.Asset=r.ReadInt32();pose.X=r.ReadSingle();pose.Y=r.ReadSingle();pose.Z=r.ReadSingle();
                pose.Sx=r.ReadSingle();pose.Sy=r.ReadSingle();pose.Angle=r.ReadSingle();pose.Flip=r.ReadByte();pose.Layer=r.ReadInt32();pose.Order=r.ReadInt32();
                if(!float.IsFinite(pose.X)||!float.IsFinite(pose.Y)||!float.IsFinite(pose.Z)||!float.IsFinite(pose.Angle)||!float.IsFinite(pose.Sx)||!float.IsFinite(pose.Sy))throw new InvalidDataException("Death pose");
            }
            if(!hit.Player||hit.Dead||!_viewActive||scene!=_scene||_shownHits.Count>=256)continue;
            _shownHits.Add((hit,Time.unscaledTime));
        }
    }
    private Material? FlashMaterial()
    {
        if(_flashMaterial==null){var shader=Shader.Find("GUI/Text Shader");if(shader!=null)_flashMaterial=new Material(shader);}
        return _flashMaterial;
    }
    private void UpdateImpacts()
    {
        float now=Time.unscaledTime;
        _shownHits.RemoveAll(h=>now-h.At>.48f);
        foreach(var entry in _shownHits){
            if(now-entry.At>.095f||entry.Hit.Dead||!_remoteObjects.TryGetValue(entry.Hit.Renderer,out var sprite)||sprite==null)continue;
            if(FlashMaterial()==null)return;
            sprite.sharedMaterial=_flashMaterial;sprite.color=Color.red;
        }
    }
    private Game::VampireSurvivors.Objects.DamageNumberManager? _numbers;
    private void CaptureDamageDigits(List<WorldSprite> world)
    {
        if(_numbers==null)_numbers=UnityEngine.Object.FindObjectOfType<Game::VampireSurvivors.Objects.DamageNumberManager>();
        var blitter=_numbers?._blitter;
        if(blitter==null||blitter.Children==null)return;
        var layer=blitter.GetComponent<MeshRenderer>();
        if(layer==null||!layer.enabled)return;
        foreach(var bob in blitter.Children){
            if(bob==null||bob._disposed||bob.Sprite==null||bob.vertexData==null||bob.vertexData.Length<4)continue;
            var sprite=bob.Sprite;var pos=bob.Position;var scale=bob.Scale;
            float w=bob.halfSize.x*scale.x,h=bob.halfSize.y*scale.y;
            if(w<=0||h<=0)continue;
            var state=new RenderState{Id=long.MinValue/2+bob.Pointer.ToInt64(),Asset=HudAsset(sprite),
                X=pos.x,Y=pos.y,Sx=2*w/sprite.bounds.size.x,Sy=2*h/sprite.bounds.size.y,
                Layer=layer.sortingLayerID,Order=layer.sortingOrder,Color=Pack(bob.vertexData[0].color),Flip=32};
            var vertices=bob.vertexData;
            Vector2 uvMid=(vertices[0].uv+vertices[1].uv+vertices[2].uv+vertices[3].uv)*.25f;
            for(int i=0;i<4;i++){
                var v=vertices[i];uint colour=Pack(v.color);
                if(v.uv.y>uvMid.y){if(v.uv.x>uvMid.x)state.DigitTR=colour;else state.DigitTL=colour;}
                else if(v.uv.x>uvMid.x)state.DigitBR=colour;else state.Color=colour;
            }
            world.Add(new WorldSprite(state,pos.x-w,pos.y-h,pos.x+w,pos.y+h,false));
        }
    }    private readonly Dictionary<long,(Mesh Mesh,MeshRenderer Renderer)> _digitMeshes=new();
    private readonly Dictionary<long,(int Sprite,uint BottomLeft,uint BottomRight,uint TopLeft,uint TopRight)> _digitAppearance=new();
    private Material? _digitMaterial;
    private readonly MaterialPropertyBlock _digitProperties=new();
    private void ApplyDigitColours(SpriteRenderer source,Sprite sprite,RenderState state)
    {
        if(state.Color==state.DigitTL&&state.Color==state.DigitTR&&state.Color==state.DigitBR){
            source.forceRenderingOff=false;
            if(_digitMeshes.TryGetValue(state.Id,out var previous))previous.Renderer.enabled=false;
            return;
        }
        if(_digitMaterial==null){var shader=Shader.Find("Sprites/Default");if(shader==null)return;_digitMaterial=new Material(shader);}
        if(!_digitMeshes.TryGetValue(state.Id,out var glyph)){
            var obj=new GameObject("Damage digit");obj.layer=source.gameObject.layer;obj.transform.SetParent(source.transform,false);
            var mesh=new Mesh();mesh.MarkDynamic();obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.AddComponent<MeshRenderer>();renderer.sharedMaterial=_digitMaterial;
            _digitMeshes[state.Id]=glyph=(mesh,renderer);
        }
        glyph.Renderer.sortingLayerID=state.Layer;glyph.Renderer.sortingOrder=state.Order;
        glyph.Renderer.enabled=true;source.forceRenderingOff=true;
        var appearance=(sprite.GetInstanceID(),state.Color,state.DigitBR,state.DigitTL,state.DigitTR);
        if(_digitAppearance.TryGetValue(state.Id,out var previousAppearance)&&appearance==previousAppearance)return;
        _digitAppearance[state.Id]=appearance;
        var bounds=sprite.bounds;var lo=bounds.min;var hi=bounds.max;
        var rect=sprite.textureRect;float tw=sprite.texture.width,th=sprite.texture.height;
        glyph.Mesh.vertices=new[]{new Vector3(lo.x,lo.y),new Vector3(hi.x,lo.y),new Vector3(lo.x,hi.y),new Vector3(hi.x,hi.y)};
        glyph.Mesh.uv=new[]{new Vector2(rect.xMin/tw,rect.yMin/th),new Vector2(rect.xMax/tw,rect.yMin/th),new Vector2(rect.xMin/tw,rect.yMax/th),new Vector2(rect.xMax/tw,rect.yMax/th)};
        glyph.Mesh.colors32=new Color32[]{Unpack(state.Color),Unpack(state.DigitBR),Unpack(state.DigitTL),Unpack(state.DigitTR)};
        glyph.Mesh.triangles=new[]{0,2,1,1,2,3};glyph.Renderer.sortingLayerID=state.Layer;glyph.Renderer.sortingOrder=state.Order;
        _digitProperties.Clear();_digitProperties.SetTexture("_MainTex",sprite.texture);glyph.Renderer.SetPropertyBlock(_digitProperties);
        glyph.Renderer.enabled=true;source.forceRenderingOff=true;
    }
    private void ForgetDigit(long id)
    {
        _digitAppearance.Remove(id);
        if(_digitMeshes.Remove(id,out var glyph))UnityEngine.Object.Destroy(glyph.Mesh);
    }
    private void ClearDigitMeshes()
    {
        foreach(var glyph in _digitMeshes.Values)UnityEngine.Object.Destroy(glyph.Mesh);_digitMeshes.Clear();_digitAppearance.Clear();
    }
    private void ResetFeedback()
    {
        ClearDigitMeshes();if(_digitMaterial!=null)UnityEngine.Object.Destroy(_digitMaterial);_digitMaterial=null;
        _numbers=null;ClearBattleAudio();
        _shownHits.Clear();_impacts.Clear();_heroHitHp.Clear();
        if(_flashMaterial!=null)UnityEngine.Object.Destroy(_flashMaterial);_flashMaterial=null;
    }
}
