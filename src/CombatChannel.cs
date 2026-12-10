using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace WarhammerCoop;

// Transport-neutral binary combat channel. Steam and LAN use the same framing.
internal sealed class CombatChannel
{
    internal readonly bool IsHost;
    internal int LocalSlot;
    internal readonly ConcurrentQueue<(int Peer,long Generation,byte[] Bytes)> Incoming=new();
    private readonly ConcurrentDictionary<(int Peer,byte Kind),(long Generation,byte[] Bytes)> _incomingLatest=new();
    private readonly ConcurrentDictionary<int,Peer> _peers=new();
    private long _nextPacket;
    private long _nextGeneration;
    internal int[] Peers=>new List<int>(_peers.Keys).ToArray();
    internal CombatChannel(bool host){IsHost=host;}
    internal int LocalHeroChoice;
    internal int[] HostRoster=Array.Empty<int>();
    internal bool ReturnToLobby;
    internal long PickRound;
    internal int PickSilo;
    internal int[] Catalog=Array.Empty<int>();
    internal int[] PickRoster=Array.Empty<int>();
    internal readonly Dictionary<int,long> ConfirmedPicks=new();
    internal byte[] OfferPick()
    {
        using var buffer=new MemoryStream();using var w=new BinaryWriter(buffer);
        w.Write((byte)20);w.Write(PickRound);w.Write((byte)PickRoster.Length);
        foreach(int id in PickRoster)w.Write((ushort)id);
        w.Write((byte)PickSilo);w.Write((byte)Catalog.Length);foreach(int id in Catalog)w.Write((ushort)id);
        return buffer.ToArray();
    }
    internal void ReadPickOffer(BinaryReader r)
    {
        long round=r.ReadInt64();int n=r.ReadByte();
        if(round<0||n>200||r.BaseStream.Length-r.BaseStream.Position<2*n+2)throw new InvalidDataException("Invalid selection round");
        var roster=new int[n];for(int i=0;i<n;i++){roster[i]=r.ReadUInt16();if(roster[i]<5000||roster[i]>=5200)throw new InvalidDataException("Invalid hero");}
        int silo=r.ReadByte(), count=r.ReadByte();
        if(silo>2||count>200||r.BaseStream.Length-r.BaseStream.Position!=2*count)throw new InvalidDataException("Invalid host catalog");
        var catalog=new int[count];
        for(int i=0;i<count;i++){catalog[i]=r.ReadUInt16();if(catalog[i]<5000||catalog[i]>=5200)throw new InvalidDataException("Invalid catalog hero");}
        Catalog=catalog;PickSilo=silo;PickRoster=roster;PickRound=round;
    }
    internal void ChooseHero(int id)
    {
        using var buffer=new MemoryStream();using var w=new BinaryWriter(buffer);
        w.Write((byte)21);w.Write(PickRound);w.Write(id);Send(0,buffer.ToArray());
    }
    internal void ReceivePick(int slot,byte[] bytes)
    {
        if(bytes.Length!=13)throw new InvalidDataException("Invalid hero choice");
        long token=BitConverter.ToInt64(bytes,1);int id=BitConverter.ToInt32(bytes,9);
        if(PickRound<=0||token!=PickRound||(id!=0&&Array.IndexOf(PickRoster,id)<0)||Generation(slot)==0)return;
        SetHero(slot,id);ConfirmedPicks[slot]=Generation(slot);
    }
    internal void SetHero(int slot,int id){if(_peers.TryGetValue(slot,out var peer))peer.HeroChoice=id;}
    internal string LocalIdentity=Guid.NewGuid().ToString("N");
    internal string IdentityFor(int slot)=>_peers.TryGetValue(slot,out var peer)?peer.Identity:string.Empty;
    internal int HeroFor(int slot)=>_peers.TryGetValue(slot,out var peer)?peer.HeroChoice:0;
    internal void Register(int slot,int heroChoice=0,string identity="")=>_peers.TryAdd(slot,new Peer{Identity=identity,HeroChoice=heroChoice,Generation=Interlocked.Increment(ref _nextGeneration)});
    internal long Generation(int slot)=>_peers.TryGetValue(slot,out var peer)?peer.Generation:0;
    internal int IncomingCount=>Incoming.Count+_incomingLatest.Count;
    internal void OfferRealtime(int slot,byte[] bytes)
    {
        if(bytes.Length==0||(bytes[0]!=1&&bytes[0]!=3&&bytes[0]!=9))throw new InvalidDataException("Invalid realtime combat kind");
        if(_peers.TryGetValue(slot,out var peer))OfferRealtime(slot,peer.Generation,bytes);
    }
    private void OfferRealtime(int slot,long generation,byte[] bytes)
    {
        // A finishing old receive must not replace a new connection's snapshot.
        _incomingLatest.AddOrUpdate((slot,bytes[0]),(generation,bytes),
            (_,current)=>current.Generation>generation?current:(generation,bytes));
    }
    internal List<(int Peer,byte[] Bytes)> TakeIncoming(int limit=64)
    {
        var result=new List<(int Peer,byte[] Bytes)>();
        // A burst of old snapshots must never turn into seconds of replay.
        foreach(var key in _incomingLatest.Keys)
        {
            if(result.Count>=limit)break;
            if(_incomingLatest.TryRemove(key,out var packet)&&Generation(key.Peer)==packet.Generation)
                result.Add((key.Peer,packet.Bytes));
        }
        for(int i=0;i<limit&&result.Count<limit&&Incoming.TryDequeue(out var packet);i++)
            if(Generation(packet.Peer)==packet.Generation)result.Add((packet.Peer,packet.Bytes));
        return result;
    }
    internal List<byte[]> TakeRealtime(int slot)
    {
        var result=new List<byte[]>();if(!_peers.TryGetValue(slot,out var peer))return result;
        lock(peer.Latest)
        {
            int count=peer.LatestKinds.Count;
            for(int i=0;i<count;i++)
            {
                byte kind=peer.LatestKinds.Dequeue();
                if(kind==1||kind==3||kind==9){result.Add(peer.Latest[kind]);peer.Latest.Remove(kind);}
                else peer.LatestKinds.Enqueue(kind);
            }
        }
        return result;
    }
    internal void Remove(int slot)=>_peers.TryRemove(slot,out _);
    internal void Send(int slot,byte[] bytes,bool replaceable=false)
    {
        if(bytes.Length<1 || bytes.Length>16*1024*1024)throw new InvalidDataException("Invalid combat packet size");
        if(!_peers.TryGetValue(slot,out var peer))return;
        if(replaceable)
        {
            lock(peer.Latest)
            {
                if(!peer.Latest.ContainsKey(bytes[0]))peer.LatestKinds.Enqueue(bytes[0]);
                peer.Latest[bytes[0]]=bytes;
            }
        }
        else {if(Interlocked.Add(ref peer.QueuedBytes,bytes.Length)>32*1024*1024){Interlocked.Add(ref peer.QueuedBytes,-bytes.Length);throw new IOException("Combat asset queue is full");}if(bytes[0]==5||bytes[0]==6||bytes[0]==7||bytes[0]==10||bytes[0]==11||bytes[0]==14)peer.Control.Enqueue(bytes);else peer.Reliable.Enqueue(bytes);}
    }
    internal List<WireMessage> Drain(int slot,int limit=32)
    {
        var result=new List<WireMessage>();if(!_peers.TryGetValue(slot,out var peer))return result;
        while(result.Count<limit)
        {
            if(peer.Fragments.Count==0)
            {
                byte[]? bytes;
                bytes=null;
                // Alternate bulk assets with current snapshots at packet
                // boundaries. Continuous HUD/assets must not starve movement.
                if(peer.Control.TryDequeue(out bytes))Interlocked.Add(ref peer.QueuedBytes,-bytes.Length);
                if(bytes==null&&peer.PreferLatest)bytes=TakeLatest(peer);
                if(bytes==null&&peer.Reliable.TryDequeue(out bytes))Interlocked.Add(ref peer.QueuedBytes,-bytes.Length);
                if(bytes==null)bytes=TakeLatest(peer);
                peer.PreferLatest=!peer.PreferLatest;
                if(bytes==null)break;
                int count=(bytes.Length+4095)/4096;long id=Interlocked.Increment(ref _nextPacket);
                for(int i=0;i<count;i++)peer.Fragments.Enqueue(new WireMessage{Kind="combat",Build=Protocol.Build,
                    PacketId=id,ChunkIndex=i,ChunkCount=count,ByteCount=bytes.Length,
                    Data=Convert.ToBase64String(bytes,i*4096,Math.Min(4096,bytes.Length-i*4096))});
            }
            result.Add(peer.Fragments.Dequeue());
        }
        return result;
    }
    private static byte[]? TakeLatest(Peer peer)
    {
        lock(peer.Latest)
        {
            if(peer.LatestKinds.Count==0)return null;
            byte kind=peer.LatestKinds.Dequeue();var bytes=peer.Latest[kind];peer.Latest.Remove(kind);return bytes;
        }
    }
    internal void Accept(int slot,WireMessage message)
    {
        if(!_peers.TryGetValue(slot,out var peer))return;
        Protocol.Validate(message);
        if(message.Kind!="combat" || message.Build!=Protocol.Build)throw new InvalidDataException("Invalid combat envelope");
        if(message.ChunkIndex==0)
        {
            peer.Buffer?.Dispose();peer.Buffer=new MemoryStream(message.ByteCount);peer.Expected=0;
            peer.PacketId=message.PacketId;peer.Count=message.ChunkCount;peer.Size=message.ByteCount;
        }
        if(peer.Buffer==null || peer.PacketId!=message.PacketId || peer.Expected!=message.ChunkIndex ||
            peer.Count!=message.ChunkCount || peer.Size!=message.ByteCount)throw new InvalidDataException("Combat fragments out of sequence");
        byte[] chunk;
        try{chunk=Convert.FromBase64String(message.Data);}catch(FormatException e){throw new InvalidDataException("Invalid combat encoding",e);}
        if(chunk.Length<1 || chunk.Length>4096 || peer.Buffer.Length+chunk.Length>peer.Size)throw new InvalidDataException("Invalid combat fragment");
        peer.Buffer.Write(chunk,0,chunk.Length);peer.Expected++;
        if(peer.Expected==peer.Count)
        {
            if(peer.Buffer.Length!=peer.Size)throw new InvalidDataException("Incomplete combat packet");
            var complete=peer.Buffer.ToArray();peer.Buffer.Dispose();peer.Buffer=null;
            if(complete[0]==1||complete[0]==3||complete[0]==9)OfferRealtime(slot,peer.Generation,complete);
            else Incoming.Enqueue((slot,peer.Generation,complete));
        }
    }
    private sealed class Peer
    {
        internal string Identity=string.Empty;
        internal int HeroChoice;
        internal long Generation;
        internal readonly ConcurrentQueue<byte[]> Reliable=new();
        internal readonly ConcurrentQueue<byte[]> Control=new();
        internal readonly Dictionary<byte,byte[]> Latest=new();
        internal readonly Queue<byte> LatestKinds=new();
        internal bool PreferLatest;
        internal int QueuedBytes;
        internal readonly Queue<WireMessage> Fragments=new();
        internal MemoryStream? Buffer;
        internal long PacketId;
        internal int Expected,Count,Size;
    }
}

