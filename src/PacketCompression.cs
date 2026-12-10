using System;
using System.IO;
using System.IO.Compression;

namespace WarhammerCoop;
internal static class PacketCompression
{
    internal static byte[] Compress(byte[] bytes)
    {
        using var output=new MemoryStream();
        using(var stream=new DeflateStream(output,CompressionLevel.Fastest,true))stream.Write(bytes,0,bytes.Length);
        return output.ToArray();
    }
    internal static byte[] Expand(byte[] bytes,int expected,int maximum)
    {
        if(expected<1||expected>maximum)throw new InvalidDataException("Invalid expanded packet size");
        using var input=new MemoryStream(bytes,false);using var stream=new DeflateStream(input,CompressionMode.Decompress);
        var result=new byte[expected];int offset=0;
        while(offset<expected){int count=stream.Read(result,offset,expected-offset);if(count==0)throw new InvalidDataException("Truncated compressed packet");offset+=count;}
        if(stream.ReadByte()!=-1)throw new InvalidDataException("Expanded packet exceeds declared size");
        return result;
    }
}
