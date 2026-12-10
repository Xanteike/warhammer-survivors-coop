using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace WarhammerCoop;

internal sealed class CampaignTransfer
{
    private const int ChunkSize=4096;
    private readonly string _root;
    private readonly Action<string>? _received;
    private readonly bool _host;
    private MemoryStream? _incoming;
    private string _id="",_hash="";
    private int _next,_count,_size;

    internal CampaignTransfer(string root,bool host,Action<string>? received=null)
    { _root=Path.GetFullPath(root);_host=host;_received=received; }

    internal List<WireMessage> Capture(ref string previousHash)
    {
        var result=new List<WireMessage>();
        if(!_host)throw new InvalidOperationException("Only a host may publish a campaign.");
        string save=Path.Combine(_root,"SaveData.sav");
        if(!File.Exists(save))return result;
        byte[] bytes=File.ReadAllBytes(save);
        if(bytes.Length==0 || bytes.Length>8*1024*1024)throw new InvalidDataException("Campaign save exceeds the supported size.");
        string hash=Convert.ToHexString(SHA256.HashData(bytes));
        if(hash==previousHash)return result;
        using var manifest=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(_root,"campaign.json")));
        string id=manifest.RootElement.GetProperty("id").GetString()!;
        if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException("Invalid local campaign ID.");
        int count=(bytes.Length+ChunkSize-1)/ChunkSize;
        for(int i=0;i<count;i++)
        {
            int n=Math.Min(ChunkSize,bytes.Length-i*ChunkSize);
            result.Add(new WireMessage{Kind="campaign",Build=Protocol.Build,CampaignId=id,SnapshotHash=hash,
                ChunkIndex=i,ChunkCount=count,ByteCount=bytes.Length,Data=Convert.ToBase64String(bytes,i*ChunkSize,n)});
        }
        previousHash=hash;return result;
    }

    internal void Accept(WireMessage message)
    {
        if(_host)throw new InvalidOperationException("A host never accepts guest campaign writes.");
        // Revalidate even when callers already used Protocol.Decode.
        Protocol.Validate(message);
        if(message.Kind!="campaign" || message.Build!=Protocol.Build || !Guid.TryParseExact(message.CampaignId,"N",out _) ||
            message.SnapshotHash.Length!=64)throw new InvalidDataException("Invalid campaign identity.");
        if(message.ChunkIndex==0)
        {
            _incoming?.Dispose();_incoming=new MemoryStream(message.ByteCount);
            _id=message.CampaignId;_hash=message.SnapshotHash;_count=message.ChunkCount;_size=message.ByteCount;_next=0;
        }
        if(_incoming==null || message.ChunkIndex!=_next || message.CampaignId!=_id || message.SnapshotHash!=_hash ||
            message.ChunkCount!=_count || message.ByteCount!=_size)throw new InvalidDataException("Campaign chunks are out of sequence.");
        byte[] bytes;
        try{bytes=Convert.FromBase64String(message.Data);}catch(FormatException e){throw new InvalidDataException("Invalid campaign encoding.",e);}
        if(bytes.Length==0 || bytes.Length>ChunkSize || _incoming.Length+bytes.Length>_size)throw new InvalidDataException("Invalid campaign chunk size.");
        _incoming.Write(bytes,0,bytes.Length);_next++;
        if(_next!=_count)return;
        byte[] complete=_incoming.ToArray();_incoming.Dispose();_incoming=null;
        if(complete.Length!=_size || Convert.ToHexString(SHA256.HashData(complete))!=_hash)throw new InvalidDataException("Campaign checksum mismatch.");
        string folder=Path.Combine(_root,_id);Directory.CreateDirectory(folder);
        string target=Path.Combine(folder,"SaveData.sav");
        string temp=Path.Combine(folder,"snapshot-"+Guid.NewGuid().ToString("N")+".tmp");
        using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {output.Write(complete,0,complete.Length);output.Flush(true);}
        File.Move(temp,target,true);
        File.WriteAllText(Path.Combine(folder,"campaign.json"),JsonSerializer.Serialize(new{format=1,id=_id,authority="remote-host",hash=_hash}));
        _received?.Invoke(folder);
    }
}
