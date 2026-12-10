using System;
using System.Collections.Generic;
using UnityEngine;

namespace WarhammerCoop;

// IDs are per-process. The atlas and source rectangle identify the same game
// asset across installations without reading its pixels back from the GPU.
internal sealed class GuestSpriteLibrary
{
    internal const string FlamePrefix="CoopFlameRegion/";
    internal const string TexturePrefix="CoopHudTexture/";
    private readonly Dictionary<string,List<Sprite>> _sprites=new(StringComparer.Ordinal);
    private readonly Dictionary<string,List<Texture2D>> _textures=new(StringComparer.Ordinal);
    private bool _ready;
    internal void Prepare()
    {
        if(_ready)return;
        foreach(var sprite in Resources.FindObjectsOfTypeAll<Sprite>())
            if(sprite!=null)Add(_sprites,sprite.name,sprite);
        foreach(var texture in Resources.FindObjectsOfTypeAll<Texture2D>())
            if(texture!=null)Add(_textures,texture.name,texture);
        _ready=true;
    }
    private static void Add<T>(Dictionary<string,List<T>> index,string name,T asset)
    {
        if(string.IsNullOrEmpty(name))return;
        if(!index.TryGetValue(name,out var list))index[name]=list=new List<T>();
        list.Add(asset);
    }
    internal Sprite? Resolve(string name,string atlas,Rect rect,Vector2 pivot,float ppu,out bool wrapper)
    {
        wrapper=false;
        if(!_ready)return null;
        if(name.StartsWith(FlamePrefix,StringComparison.Ordinal)&&_textures.TryGetValue(atlas,out var sheets)){
            Texture2D? match=null;
            foreach(var sheet in sheets){
                if(sheet==null||name!=FlamePrefix+sheet.width+"x"+sheet.height+"/"+atlas)continue;
                if(match!=null)return null;match=sheet;
            }
            if(match==null||rect.x<0||rect.y<0||rect.width<=0||rect.height<=0||rect.xMax>match.width||rect.yMax>match.height||ppu!=100)return null;
            wrapper=true;return Sprite.Create(match,rect,new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect);
        }
        if(name==TexturePrefix+atlas&&_textures.TryGetValue(atlas,out var textures))
        {
            Texture2D? match=null;
            foreach(var t in textures)
            {
                if(t==null||t.width!=rect.width||t.height!=rect.height)continue;
                if(match!=null)return null;
                match=t;
            }
            if(match==null||rect.x!=0||rect.y!=0||ppu!=100)return null;
            wrapper=true;return Sprite.Create(match,rect,new Vector2(.5f,.5f),100);
        }
        if(!_sprites.TryGetValue(name,out var candidates))return null;
        Sprite? result=null;
        foreach(var sprite in candidates)
        {
            if(sprite==null||sprite.texture==null||sprite.texture.name!=atlas||sprite.rect!=rect||sprite.pivot!=pivot||sprite.pixelsPerUnit!=ppu)continue;
            if(result!=null)return null;
            result=sprite;
        }
        return result;
    }
    internal void Clear(){_sprites.Clear();_textures.Clear();_ready=false;}
}
