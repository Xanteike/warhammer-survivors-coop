using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace WarhammerCoop;
internal sealed record HudSpriteReference(int Id,string Name,string Atlas,float X,float Y,float Width,float Height,float PivotX,float PivotY,float PixelsPerUnit)
{
    internal byte[] Encode()
    {
        using var buffer=new MemoryStream();using var writer=new BinaryWriter(buffer);
        writer.Write((byte)15);writer.Write(Id);writer.Write(Name);writer.Write(Atlas);
        writer.Write(X);writer.Write(Y);writer.Write(Width);writer.Write(Height);
        writer.Write(PivotX);writer.Write(PivotY);writer.Write(PixelsPerUnit);return buffer.ToArray();
    }
    internal static HudSpriteReference Read(BinaryReader reader)
    {
        if(reader.BaseStream.Length>8192)throw new InvalidDataException("HUD sprite reference too large");
        var r=new HudSpriteReference(reader.ReadInt32(),reader.ReadString(),reader.ReadString(),
            reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
        if(r.Id<1||r.Id>100000||r.Name.Length==0||r.Name.Length>512||r.Atlas.Length>512||
            !float.IsFinite(r.X)||!float.IsFinite(r.Y)||!float.IsFinite(r.Width)||!float.IsFinite(r.Height)||
            !float.IsFinite(r.PivotX)||!float.IsFinite(r.PivotY)||!float.IsFinite(r.PixelsPerUnit)||
            r.Width<=0||r.Height<=0||r.PixelsPerUnit<=0||reader.BaseStream.Position!=reader.BaseStream.Length)
            throw new InvalidDataException("Invalid HUD sprite reference");
        return r;
    }
}
internal readonly record struct ParticleSample(float X,float Y,float Z,float Vx,float Vy,float Vz,float Rx,float Ry,float Rz,
    float Sx,float Sy,float Sz,float Remaining,float Lifetime,uint Color,uint Seed);
[StructLayout(LayoutKind.Sequential, Pack=4)]
internal readonly record struct FlameVertex(float X,float Y,float Z,float U,float V,uint Color);
internal struct RenderState : IEquatable<RenderState>
{
    internal long Id;
    internal int Asset,Layer,Order;
    internal float X,Y,Z,Sx,Sy,Angle,Pitch,Yaw,DepthScaleDelta;
    internal uint Color,Outline,Tint,DigitBR,DigitTL,DigitTR;
    internal int Effect;
    internal float OutlineWidth,TintStrength;
    internal byte Flip;
    internal byte DrawMode;
    internal float Width,Height,CursorProportion;
    internal ParticleSample[]? Particles;

    internal FlameVertex[]? Vertices;
    internal ushort[]? Indices;
    public bool Equals(RenderState other)
    {
        return Id==other.Id && Asset==other.Asset && Layer==other.Layer && Order==other.Order &&
            X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z) &&
            Sx.Equals(other.Sx) && Sy.Equals(other.Sy) && Angle.Equals(other.Angle) && Pitch.Equals(other.Pitch) && Yaw.Equals(other.Yaw) && DepthScaleDelta.Equals(other.DepthScaleDelta) &&
            Effect==other.Effect&&Outline==other.Outline&&Tint==other.Tint&&OutlineWidth==other.OutlineWidth&&TintStrength==other.TintStrength&&Color==other.Color && DigitBR==other.DigitBR && DigitTL==other.DigitTL && DigitTR==other.DigitTR && Flip==other.Flip && DrawMode==other.DrawMode &&
            Width.Equals(other.Width) && Height.Equals(other.Height) && CursorProportion.Equals(other.CursorProportion) &&
            ReferenceEquals(Vertices,other.Vertices) && ReferenceEquals(Indices,other.Indices) &&
            (ReferenceEquals(Particles,other.Particles) || (Particles!=null && other.Particles!=null && Particles.AsSpan().SequenceEqual(other.Particles)));
    }
}
internal struct PlayerState
{
    internal int Slot,Level,Renderer;
    internal float X,Y,Hp,MaxHp;
    internal bool Dead;
    internal float ReviveProgress;
}
internal readonly record struct GroundWarning(int Id,byte Shape,float X,float Y,float Z,float Rx,float Ry,float Rz,float Sx,float Sy,float Sz,uint Color,float Alpha,float Length,int Layer,int Order);
internal sealed class CombatFrame
{
    internal long Scene,Tick;
    internal float Ortho,CameraX,CameraY,CameraZ=-10;
    internal bool ScriptedCamera;
    internal int Enemies;
    internal float Elapsed;
    internal string Phase="";
    internal List<GroundWarning> Warnings=new();
    internal List<PlayerState> Players=new();
    internal List<RenderState> Sprites=new();
}
internal static class CombatWire
{
    internal static byte[] End(long scene)
    {using var b=new MemoryStream();using var w=new BinaryWriter(b);w.Write((byte)7);w.Write(scene);return b.ToArray();}
    internal static byte[] Input(float x,float y)
    {using var b=new MemoryStream();using var w=new BinaryWriter(b);w.Write((byte)1);w.Write(x);w.Write(y);return b.ToArray();}
    internal static (float X,float Y) ReadInput(byte[] bytes)
    {
        if(bytes.Length!=9 || bytes[0]!=1)throw new InvalidDataException("Invalid player input");
        float x=BitConverter.ToSingle(bytes,1),y=BitConverter.ToSingle(bytes,5);
        if(!float.IsFinite(x)||!float.IsFinite(y)||x*x+y*y>1.01f)throw new InvalidDataException("Invalid input vector");return(x,y);
    }
    internal static byte[] Asset(int id,float ppu,float px,float py,byte[] png,float left=0,float bottom=0,float right=0,float top=0,byte filter=0)
    {using var b=new MemoryStream();using var w=new BinaryWriter(b);w.Write((byte)2);w.Write(id);w.Write(ppu);w.Write(px);w.Write(py);w.Write(left);w.Write(bottom);w.Write(right);w.Write(top);w.Write(filter);w.Write(png.Length);w.Write(png);return b.ToArray();}
    internal static byte[] Frame(CombatFrame f)
    {
        using var b=new MemoryStream();using var w=new BinaryWriter(b);w.Write((byte)3);w.Write(f.Scene);w.Write(f.Tick);w.Write(f.Ortho);w.Write(f.Enemies);
        w.Write(f.CameraZ);w.Write(f.ScriptedCamera);if(f.ScriptedCamera){w.Write(f.CameraX);w.Write(f.CameraY);}
        w.Write(f.Elapsed);w.Write(f.Phase);
        w.Write(f.Players.Count);foreach(var p in f.Players){w.Write(p.Slot);w.Write(p.Level);w.Write(p.Renderer);w.Write(p.X);w.Write(p.Y);w.Write(p.Hp);w.Write(p.MaxHp);w.Write(p.Dead);w.Write(p.ReviveProgress);}
        w.Write((ushort)f.Warnings.Count);
        foreach(var z in f.Warnings){
            w.Write(z.Id);w.Write(z.Shape);w.Write(z.X);w.Write(z.Y);w.Write(z.Z);w.Write(z.Rx);w.Write(z.Ry);w.Write(z.Rz);
            w.Write(z.Sx);w.Write(z.Sy);w.Write(z.Sz);w.Write(z.Color);w.Write(z.Alpha);w.Write(z.Length);w.Write(z.Layer);w.Write(z.Order);
        }
        WriteSprites(w,f.Sprites);return b.ToArray();
    }
    internal static byte[] Map(long scene,List<RenderState> sprites)
    {using var b=new MemoryStream();using var w=new BinaryWriter(b);w.Write((byte)4);w.Write(scene);WriteSprites(w,sprites);return b.ToArray();}
    internal static CombatFrame ReadFrame(BinaryReader r)
    {
        var f=new CombatFrame{Scene=r.ReadInt64(),Tick=r.ReadInt64(),Ortho=Finite(r.ReadSingle()),Enemies=r.ReadInt32()};
        if(f.Ortho<.01f||f.Ortho>100||f.Enemies<0||f.Enemies>100000)throw new InvalidDataException("Invalid world dimensions");
        f.CameraZ=Finite(r.ReadSingle());f.ScriptedCamera=r.ReadBoolean();if(f.ScriptedCamera){f.CameraX=Finite(r.ReadSingle());f.CameraY=Finite(r.ReadSingle());}
        f.Elapsed=Finite(r.ReadSingle());f.Phase=r.ReadString();if(f.Phase.Length>100)throw new InvalidDataException("Invalid game phase");
        int count=r.ReadInt32();if(count<0||count>4)throw new InvalidDataException("Invalid player count");
        for(int i=0;i<count;i++){
            var p=new PlayerState{Slot=r.ReadInt32(),Level=r.ReadInt32(),Renderer=r.ReadInt32(),X=Finite(r.ReadSingle()),Y=Finite(r.ReadSingle()),Hp=Finite(r.ReadSingle()),MaxHp=Finite(r.ReadSingle()),Dead=r.ReadBoolean(),ReviveProgress=Finite(r.ReadSingle())};
            if(p.Slot<0||p.Slot>3||p.MaxHp<0||p.MaxHp>100000000||p.ReviveProgress<0||p.ReviveProgress>1)throw new InvalidDataException("Invalid player state");f.Players.Add(p);
        }
        int warnings=r.ReadUInt16();if(warnings>1024)throw new InvalidDataException("Ground warning count");
        for(int i=0;i<warnings;i++){
            int id=r.ReadInt32();byte shape=r.ReadByte();if(shape>2)throw new InvalidDataException("Ground warning shape");
            f.Warnings.Add(new GroundWarning(id,shape,Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),r.ReadUInt32(),Finite(r.ReadSingle()),Finite(r.ReadSingle()),r.ReadInt32(),r.ReadInt32()));
        }
        f.Sprites=ReadSprites(r);return f;
    }
    private static void WriteSprites(BinaryWriter w,List<RenderState> sprites)
    {
        w.Write(sprites.Count);foreach(var s in sprites){w.Write(s.Id);w.Write(s.Asset);w.Write(s.Layer);w.Write(s.Order);w.Write(s.X);w.Write(s.Y);w.Write(s.Z);w.Write(s.Sx);w.Write(s.Sy);w.Write(s.Angle);w.Write(s.Color);w.Write((byte)(s.Flip|(s.Effect!=0?8:0)));if((s.Flip&32)!=0){w.Write(s.DigitBR);w.Write(s.DigitTL);w.Write(s.DigitTR);}if(s.Effect!=0){w.Write(s.Effect);w.Write(s.Outline);w.Write(s.OutlineWidth);w.Write(s.Tint);w.Write(s.TintStrength);}if((s.Flip&4)!=0)w.Write(s.CursorProportion);bool tilted=s.Pitch!=0||s.Yaw!=0||s.DepthScaleDelta!=0;
            w.Write((byte)(s.DrawMode|(tilted?128:0)));w.Write(s.Width);w.Write(s.Height);
            if(tilted){w.Write(s.Pitch);w.Write(s.Yaw);w.Write(s.DepthScaleDelta);}
            if(s.DrawMode==5){
                w.Write((ushort)s.Vertices!.Length);w.Write((ushort)s.Indices!.Length);
                w.Write(MemoryMarshal.AsBytes(s.Vertices.AsSpan()));
                w.Write(MemoryMarshal.AsBytes(s.Indices.AsSpan()));
            }
            if(s.DrawMode==3){
                w.Write((byte)(s.Particles?.Length??0));
                if(s.Particles!=null)foreach(var p in s.Particles){
                    w.Write(p.X);w.Write(p.Y);w.Write(p.Z);w.Write(p.Vx);w.Write(p.Vy);w.Write(p.Vz);
                    w.Write(p.Rx);w.Write(p.Ry);w.Write(p.Rz);w.Write(p.Sx);w.Write(p.Sy);w.Write(p.Sz);
                    w.Write(p.Remaining);w.Write(p.Lifetime);w.Write(p.Color);w.Write(p.Seed);
                }
            }
        }
    }
    internal static List<RenderState> ReadSprites(BinaryReader r)
    {
        int count=r.ReadInt32();if(count<0||count>30000)throw new InvalidDataException("World object limit exceeded");var result=new List<RenderState>(count);
        for(int i=0;i<count;i++)
        {
            var s=new RenderState{Id=r.ReadInt64(),Asset=r.ReadInt32(),Layer=r.ReadInt32(),Order=r.ReadInt32(),X=Finite(r.ReadSingle()),Y=Finite(r.ReadSingle()),Z=Finite(r.ReadSingle()),Sx=Finite(r.ReadSingle()),Sy=Finite(r.ReadSingle()),Angle=Finite(r.ReadSingle()),Color=r.ReadUInt32(),Flip=r.ReadByte()};if((s.Flip&32)!=0){s.DigitBR=r.ReadUInt32();s.DigitTL=r.ReadUInt32();s.DigitTR=r.ReadUInt32();}if((s.Flip&8)!=0){s.Flip&=247;s.Effect=r.ReadInt32();s.Outline=r.ReadUInt32();s.OutlineWidth=Finite(r.ReadSingle());s.Tint=r.ReadUInt32();s.TintStrength=Finite(r.ReadSingle());}if((s.Flip&4)!=0)s.CursorProportion=Finite(r.ReadSingle());s.DrawMode=r.ReadByte();s.Width=Finite(r.ReadSingle());s.Height=Finite(r.ReadSingle());
            if((s.DrawMode&128)!=0){s.DrawMode&=127;s.Pitch=Finite(r.ReadSingle());s.Yaw=Finite(r.ReadSingle());s.DepthScaleDelta=Finite(r.ReadSingle());}
            if(s.DrawMode>5||(s.DrawMode==5&&s.Asset<=0)||(s.DrawMode==4&&(s.Asset<=0||(s.Flip&128)==0))||s.Width<0||s.Height<0||(s.DrawMode==3&&(s.Effect==0||s.Asset!=0)))throw new InvalidDataException("Invalid sprite geometry");
            if(s.DrawMode==5){
                int n=r.ReadUInt16(),m=r.ReadUInt16();
                if(n<4||n>8192||m==0||m>12288||m%3!=0||r.BaseStream.Length-r.BaseStream.Position<24L*n+2L*m)throw new InvalidDataException("Invalid flame mesh");
                s.Vertices=new FlameVertex[n];s.Indices=new ushort[m];
                for(int j=0;j<n;j++)s.Vertices[j]=new FlameVertex(Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),r.ReadUInt32());
                for(int j=0;j<m;j++){ushort index=r.ReadUInt16();if(index>=n)throw new InvalidDataException("Invalid flame triangle");s.Indices[j]=index;}
            }
            if(s.DrawMode==3){
                int n=r.ReadByte();if(n>128)throw new InvalidDataException("Particle sample count");
                if(n>0){s.Particles=new ParticleSample[n];
                    for(int j=0;j<n;j++)s.Particles[j]=new ParticleSample(Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),
                        Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),
                        Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),Finite(r.ReadSingle()),r.ReadUInt32(),r.ReadUInt32());
                }
            }
            result.Add(s);
        }
        return result;
    }
    private static float Finite(float f){if(!float.IsFinite(f)||Math.Abs(f)>1000000)throw new InvalidDataException("Invalid world number");return f;}
}
