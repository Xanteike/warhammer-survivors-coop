using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace WarhammerCoop;
// Independent, disposable snapshots. A small assembly window tolerates network
// reordering without replaying completed snapshots behind the displayed world.
internal static class RealtimeWire
{
    internal const int Payload=1152,Header=25,MaxEncoded=256*Payload,MaxRaw=2*1024*1024;
    private const uint Magic=0x34524357;
    internal static bool Allowed(byte kind)=>kind==1||kind==3||kind==9||kind==12||kind==13;
    internal static List<byte[]> Encode(long sequence,byte[] bytes)
    {
        if(sequence<=0||bytes.Length<1||bytes.Length>MaxRaw||!Allowed(bytes[0]))throw new InvalidDataException("Invalid realtime snapshot");
        var packed=PacketCompression.Compress(bytes);
        if(packed.Length>MaxEncoded)throw new InvalidDataException("Realtime snapshot too large");
        int count=(packed.Length+Payload-1)/Payload;var result=new List<byte[]>(count);
        for(int i=0;i<count;i++)
        {
            using var output=new MemoryStream();using var writer=new BinaryWriter(output);
            writer.Write(Magic);writer.Write(sequence);writer.Write(bytes[0]);writer.Write((ushort)i);writer.Write((ushort)count);
            writer.Write(bytes.Length);writer.Write(packed.Length);
            writer.Write(packed,i*Payload,Math.Min(Payload,packed.Length-i*Payload));result.Add(output.ToArray());
        }
        return result;
    }
    internal sealed class Receiver
    {
        private const int InflightPerKind=4;
        private readonly Dictionary<byte,SortedDictionary<long,Assembly>> _pending=new();
        private readonly Dictionary<byte,long> _delivered=new();
        internal byte[]? Accept(byte[] datagram)
        {
            if(datagram.Length<=Header||datagram.Length>Header+Payload)throw new InvalidDataException("Invalid realtime datagram size");
            using var reader=new BinaryReader(new MemoryStream(datagram,false));
            if(reader.ReadUInt32()!=Magic)throw new InvalidDataException("Invalid realtime header");
            long sequence=reader.ReadInt64();byte kind=reader.ReadByte();int index=reader.ReadUInt16(),count=reader.ReadUInt16();
            int raw=reader.ReadInt32(),size=reader.ReadInt32();int length=datagram.Length-Header;
            if(sequence<=0||!Allowed(kind)||raw<1||raw>MaxRaw||size<1||size>MaxEncoded||count!=(size+Payload-1)/Payload||index>=count||length!=Math.Min(Payload,size-index*Payload))throw new InvalidDataException("Invalid realtime fragments");
            if(_delivered.TryGetValue(kind,out long last)&&sequence<=last)return null;
            if(!_pending.TryGetValue(kind,out var window))
                _pending[kind]=window=new SortedDictionary<long,Assembly>();
            if(!window.TryGetValue(sequence,out var assembly))
            {
                // Interleaving the first fragments of N+1 with the final
                // fragments of N must not discard both otherwise complete frames.
                if(window.Count>=InflightPerKind)
                {
                    long oldest=window.First().Key;
                    if(sequence<oldest)return null;
                    window.Remove(oldest);
                }
                assembly=new Assembly{Raw=raw,Size=size,Buffer=new byte[size],Seen=new bool[count]};window[sequence]=assembly;
            }
            if(assembly.Raw!=raw||assembly.Size!=size||assembly.Seen.Length!=count)throw new InvalidDataException("Conflicting realtime fragments");
            if(assembly.Seen[index])return null;
            Buffer.BlockCopy(datagram,Header,assembly.Buffer,index*Payload,length);assembly.Seen[index]=true;assembly.Count++;
            if(assembly.Count<count)return null;
            var bytes=PacketCompression.Expand(assembly.Buffer,raw,MaxRaw);
            if(bytes[0]!=kind)throw new InvalidDataException("Realtime kind mismatch");
            _delivered[kind]=sequence;
            foreach(long stale in window.Keys.Where(s=>s<=sequence).ToArray())window.Remove(stale);
            return bytes;
        }
        private sealed class Assembly
        {
            internal int Raw,Size,Count;
            internal byte[] Buffer=Array.Empty<byte>();internal bool[] Seen=Array.Empty<bool>();
        }
    }
}
