using System;
using System.Collections.Generic;
using System.IO;
namespace WarhammerCoop;
internal sealed class HudElement
{
    internal int Id,Parent,Mask,Asset,Kind,ImageType,FillMethod,FillOrigin,Alignment,Style,Action=-1;
    internal bool ShowMaskGraphic,Maskable=true;
    internal float X,Y,W,H,Angle,FontSize,Fill=1,PixelsPerUnit=1;
    internal uint Color;
    internal bool Clockwise,PreserveAspect;
    internal string Text="",Term="",Arg0="",Arg1="",Font="";
    internal int Material,AnimationFps,AnimationIndex;
    internal int[] AnimationFrames=Array.Empty<int>();
    internal bool Tween,AnimationPlaying,AnimationLoop,WordWrap;
    internal float UvX,UvY,UvW=1,UvH=1;
    internal long AnchorRenderer;
    internal float AnchorX,AnchorY;
}
internal sealed class HudProperty
{
    internal string Name="";
    internal byte Kind;
    internal int Asset;
    internal float X,Y,Z,W;
}
internal sealed class HudMaterial
{
    internal int Id;
    internal string Name="",Shader="";
    internal List<HudProperty> Properties=new();
}
internal sealed class HudParticle
{
    internal int Id;
    internal int Material;
    internal int[] Sprites=Array.Empty<int>();
    internal string Path="";
    internal uint Seed;
    internal float X,Y,Sx,Sy,Angle,Time;
}
internal sealed class HudFrame
{
    internal float Width,Height;
    internal long Scene,ChoiceToken;
    internal bool Results,Paused;
    internal int Owner=-1;
    internal List<HudElement> Elements=new();
    internal List<HudMaterial> Materials=new();
    internal List<HudParticle> Particles=new();
}
internal static class HudWire
{
    internal static byte[] Write(HudFrame f)
    {
        using var b=new MemoryStream();using var w=new BinaryWriter(b);
        w.Write((byte)8);w.Write(f.Scene);w.Write(f.Results);w.Write(f.Paused);w.Write(f.Width);w.Write(f.Height);w.Write(f.ChoiceToken);w.Write(f.Owner);w.Write(f.Elements.Count);
        foreach(var e in f.Elements)
        {
            w.Write(e.Id);w.Write(e.Parent);w.Write(e.Mask);w.Write(e.ShowMaskGraphic);w.Write(e.Maskable);w.Write(e.Kind);w.Write(e.Asset);w.Write(e.X);w.Write(e.Y);w.Write(e.W);w.Write(e.H);w.Write(e.Angle);w.Write(e.Color);
            w.Write(e.ImageType);w.Write(e.FillMethod);w.Write(e.FillOrigin);w.Write(e.Fill);w.Write(e.PixelsPerUnit);w.Write(e.Clockwise);w.Write(e.PreserveAspect);
            w.Write(e.FontSize);w.Write(e.Alignment);w.Write(e.Style);w.Write(e.Text);w.Write(e.Term);if(e.Term.Length>0){w.Write(e.Arg0);w.Write(e.Arg1);}w.Write(e.Font);w.Write(e.Action);
            w.Write(e.Material);w.Write(e.Tween);w.Write(e.WordWrap);w.Write(e.UvX);w.Write(e.UvY);w.Write(e.UvW);w.Write(e.UvH);
            w.Write(e.AnimationFps);w.Write(e.AnimationIndex);w.Write(e.AnimationPlaying);w.Write(e.AnimationLoop);
            w.Write(e.AnimationFrames.Length);foreach(int frame in e.AnimationFrames)w.Write(frame);
            w.Write(e.AnchorRenderer);w.Write(e.AnchorX);w.Write(e.AnchorY);
        }
        w.Write(f.Materials.Count);foreach(var m in f.Materials)
        {
            w.Write(m.Id);w.Write(m.Name);w.Write(m.Shader);w.Write(m.Properties.Count);
            foreach(var p in m.Properties){w.Write(p.Name);w.Write(p.Kind);w.Write(p.Asset);w.Write(p.X);w.Write(p.Y);w.Write(p.Z);w.Write(p.W);}
        }
        w.Write(f.Particles.Count);foreach(var p in f.Particles)
        {w.Write(p.Id);w.Write(p.Path);w.Write(p.Seed);w.Write(p.X);w.Write(p.Y);w.Write(p.Sx);w.Write(p.Sy);w.Write(p.Angle);w.Write(p.Time);w.Write(p.Material);w.Write(p.Sprites.Length);foreach(int sprite in p.Sprites)w.Write(sprite);}
        return b.ToArray();
    }
    internal static HudFrame Read(BinaryReader r)
    {
        var f=new HudFrame{Scene=r.ReadInt64(),Results=r.ReadBoolean(),Paused=r.ReadBoolean(),Width=Number(r),Height=Number(r)};
        f.ChoiceToken=r.ReadInt64();f.Owner=r.ReadInt32();if(f.ChoiceToken<0||f.Owner< -1||f.Owner>3)throw new InvalidDataException("Invalid HUD owner");
        if(f.Width<320||f.Width>16384||f.Height<200||f.Height>16384)throw new InvalidDataException("Invalid HUD dimensions");
        int count=r.ReadInt32();if(count<0||count>2048)throw new InvalidDataException("HUD element limit exceeded");
        var ids=new Dictionary<int,HudElement>();
        for(int i=0;i<count;i++)
        {
            var e=new HudElement{Id=r.ReadInt32(),Parent=r.ReadInt32(),Mask=r.ReadInt32(),ShowMaskGraphic=r.ReadBoolean(),Maskable=r.ReadBoolean(),Kind=r.ReadInt32(),Asset=r.ReadInt32(),X=Number(r),Y=Number(r),W=Number(r),H=Number(r),Angle=Number(r),Color=r.ReadUInt32(),
                ImageType=r.ReadInt32(),FillMethod=r.ReadInt32(),FillOrigin=r.ReadInt32(),Fill=Number(r),PixelsPerUnit=Number(r),Clockwise=r.ReadBoolean(),PreserveAspect=r.ReadBoolean(),
                FontSize=Number(r),Alignment=r.ReadInt32(),Style=r.ReadInt32(),Text=r.ReadString(),Term=r.ReadString()};
            if(e.Term.Length>0){e.Arg0=r.ReadString();e.Arg1=r.ReadString();}
            e.Font=r.ReadString();e.Action=r.ReadInt32();
            e.Material=r.ReadInt32();e.Tween=r.ReadBoolean();e.WordWrap=r.ReadBoolean();e.UvX=Number(r);e.UvY=Number(r);e.UvW=Number(r);e.UvH=Number(r);
            e.AnimationFps=r.ReadInt32();e.AnimationIndex=r.ReadInt32();e.AnimationPlaying=r.ReadBoolean();e.AnimationLoop=r.ReadBoolean();
            int frames=r.ReadInt32();if(frames<0||frames>256||e.AnimationFps<0||e.AnimationFps>240||e.AnimationIndex<0||e.AnimationIndex>256)throw new InvalidDataException("Invalid HUD animation");
            e.AnimationFrames=new int[frames];for(int n=0;n<frames;n++){e.AnimationFrames[n]=r.ReadInt32();if(e.AnimationFrames[n]<1)throw new InvalidDataException("Invalid animation sprite");}
            e.AnchorRenderer=r.ReadInt64();e.AnchorX=Number(r);e.AnchorY=Number(r);
            if(e.Id==0||e.Parent==e.Id||e.Mask<0||e.Mask>2||e.Kind<0||e.Kind>2||e.Asset<0||e.Arg0.Length>1024||e.Arg1.Length>1024||e.Term.Length>1024||e.Text.Length>8000||e.Font.Length>256||e.ImageType<0||e.ImageType>3||e.FillMethod<0||e.FillMethod>4||e.Action< -1||e.Action>114||e.W<0||e.H<0||!ids.TryAdd(e.Id,e))
                throw new InvalidDataException("Invalid HUD element");
            f.Elements.Add(e);
        }
        int materials=r.ReadInt32();if(materials<0||materials>512)throw new InvalidDataException("HUD material limit exceeded");
        var materialIds=new HashSet<int>();
        for(int i=0;i<materials;i++)
        {
            var m=new HudMaterial{Id=r.ReadInt32(),Name=r.ReadString(),Shader=r.ReadString()};int countProperties=r.ReadInt32();
            if(m.Id==0||!materialIds.Add(m.Id)||m.Name.Length>256||m.Shader.Length>256||countProperties<0||countProperties>128)throw new InvalidDataException("Invalid HUD material");
            for(int n=0;n<countProperties;n++)
            {
                var p=new HudProperty{Name=r.ReadString(),Kind=r.ReadByte(),Asset=r.ReadInt32(),X=Number(r),Y=Number(r),Z=Number(r),W=Number(r)};
                if(p.Name.Length<1||p.Name.Length>256||p.Kind>4||p.Asset<0)throw new InvalidDataException("Invalid HUD material property");m.Properties.Add(p);
            }
            f.Materials.Add(m);
        }
        foreach(var e in f.Elements)if(e.Material!=0&&!materialIds.Contains(e.Material))throw new InvalidDataException("Missing HUD material");
        int particles=r.ReadInt32();if(particles<0||particles>64)throw new InvalidDataException("HUD particle limit exceeded");
        var particleIds=new HashSet<int>();
        for(int i=0;i<particles;i++)
        {
            var p=new HudParticle{Id=r.ReadInt32(),Path=r.ReadString(),Seed=r.ReadUInt32(),X=Number(r),Y=Number(r),Sx=Number(r),Sy=Number(r),Angle=Number(r),Time=Number(r)};
            p.Material=r.ReadInt32();int spriteCount=r.ReadInt32();if(spriteCount<0||spriteCount>256||(p.Material!=0&&!materialIds.Contains(p.Material)))throw new InvalidDataException("Invalid particle material");
            p.Sprites=new int[spriteCount];for(int n=0;n<spriteCount;n++){p.Sprites[n]=r.ReadInt32();if(p.Sprites[n]<1)throw new InvalidDataException("Invalid particle sprite");}
            if(p.Id==0||!particleIds.Add(p.Id)||p.Path.Length>2048||p.Time<0)throw new InvalidDataException("Invalid HUD particle");f.Particles.Add(p);
        }
        foreach(var e in f.Elements)
        {
            var visited=new HashSet<int>{e.Id};int parent=e.Parent;
            while(parent!=0&&ids.TryGetValue(parent,out var ancestor))
            {if(!visited.Add(parent))throw new InvalidDataException("Cyclic HUD hierarchy");parent=ancestor.Parent;}
        }
        if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Trailing HUD data");
        return f;
    }
    private static float Number(BinaryReader r){float n=r.ReadSingle();if(!float.IsFinite(n)||Math.Abs(n)>1000000)throw new InvalidDataException("Invalid HUD number");return n;}
}
