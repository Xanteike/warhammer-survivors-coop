using System;
using System.IO;

namespace WarhammerCoop;
internal static class ChoiceWire
{
    internal static bool IsAction(int action)=>action>=0&&action<8||action>=80&&action<=82||action>=90&&action<=97;
    internal static byte[] Selection(long token,int action)
        =>Write(6,token,action);
    internal static byte[] Suggestion(long token,int action)
        =>Write(14,token,action);
    private static byte[] Write(byte kind,long token,int action)
    {
        if(token<=0||!IsAction(action)||(kind==14&&action>=8))throw new InvalidDataException("Invalid choice selection");
        using var b=new MemoryStream();using var w=new BinaryWriter(b);
        w.Write(kind);w.Write(token);w.Write(action);return b.ToArray();
    }
    internal static (long Token,int Action) ReadSelection(byte[] bytes)
        =>Read(bytes,6);
    internal static (long Token,int Action) ReadSuggestion(byte[] bytes)
        =>Read(bytes,14);
    private static (long Token,int Action) Read(byte[] bytes,byte kind)
    {
        if(bytes.Length!=13||bytes[0]!=kind)throw new InvalidDataException("Invalid choice selection");
        using var r=new BinaryReader(new MemoryStream(bytes,false));r.ReadByte();
        long token=r.ReadInt64();int action=r.ReadInt32();
        if(token<=0||!IsAction(action)||(kind==14&&action>=8))throw new InvalidDataException("Invalid choice selection");
        return(token,action);
    }
}
