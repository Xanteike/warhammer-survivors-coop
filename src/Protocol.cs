using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WarhammerCoop;

internal sealed class WireMessage
{
    public int Protocol { get; set; } = 1;
    public string Kind { get; set; } = "hello";
    public string Build { get; set; } = "";
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public int Slot { get; set; }
    public int HeroChoice { get; set; }
    public string CampaignId { get; set; } = "";
    public string SnapshotHash { get; set; } = "";
    public string Data { get; set; } = "";
    public int ChunkIndex { get; set; }
    public int ChunkCount { get; set; }
    public int ByteCount { get; set; }
    public long PacketId { get; set; }
}

internal static class Protocol
{
    private static readonly JsonSerializerOptions EnvelopeOptions=new(){MaxDepth=4};
    internal const int MaxPacket = 16 * 1024;
    internal const string Build = "WH-2.1.6-0.3.28-experimental-1";
    // This build deliberately exposes lobby messages only. Unknown gameplay messages
    // are rejected instead of applying unvalidated state or touching a save file.
    internal static byte[] Encode(WireMessage message)
    {
        Validate(message);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        if (bytes.Length > MaxPacket) throw new InvalidDataException("Packet too large");
        if(bytes.Length<256)return bytes;
        var packed=PacketCompression.Compress(bytes);
        if(packed.Length+5>=bytes.Length)return bytes;
        using var output=new MemoryStream();using var writer=new BinaryWriter(output);
        writer.Write((byte)0xDA);writer.Write(bytes.Length);writer.Write(packed);return output.ToArray();
    }

    internal static WireMessage Decode(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxPacket) throw new InvalidDataException("Invalid packet size");
        if(bytes[0]==0xDA)
        {
            if(bytes.Length<6)throw new InvalidDataException("Truncated compressed envelope");
            bytes=PacketCompression.Expand(bytes.AsSpan(5).ToArray(),BitConverter.ToInt32(bytes,1),MaxPacket);
        }
        var message = JsonSerializer.Deserialize<WireMessage>(bytes, EnvelopeOptions);
        if (message == null) throw new InvalidDataException("Empty packet");
        Validate(message);
        return message;
    }

    internal static void Validate(WireMessage m)
    {
        if (m.Protocol != 1) throw new InvalidDataException("Protocol mismatch");
        if (m.Kind != "hello" && m.Kind != "welcome" && m.Kind != "status" && m.Kind != "reject" && m.Kind != "bye" && m.Kind != "campaign" && m.Kind != "combat")
            throw new InvalidDataException("Unsupported message");
        if (m.Name == null || m.Name.Length > 64 || m.Text == null || m.Text.Length > 512 ||
            m.Build == null || m.Build.Length > 80 || m.Slot < 0 || m.Slot > 3)
            throw new InvalidDataException("Invalid message fields");
        if(m.Data==null || m.Data.Length>5500 || m.CampaignId==null || m.CampaignId.Length>32 ||
            m.SnapshotHash==null || m.SnapshotHash.Length>64)throw new InvalidDataException("Invalid campaign fields");
        if(m.Kind=="campaign" && (m.ChunkCount<1 || m.ChunkCount>2048 || m.ChunkIndex<0 ||
            m.ChunkIndex>=m.ChunkCount || m.ByteCount<1 || m.ByteCount>8*1024*1024))
            throw new InvalidDataException("Invalid campaign bounds");
        if(m.Kind=="combat" && (m.PacketId<1 || m.ChunkCount<1 || m.ChunkCount>4096 || m.ChunkIndex<0 ||
            m.ChunkIndex>=m.ChunkCount || m.ByteCount<1 || m.ByteCount>16*1024*1024))throw new InvalidDataException("Invalid combat bounds");
    }

    internal static async Task WriteFrame(Stream stream, byte[] bytes, CancellationToken token)
    {
        if (bytes.Length == 0 || bytes.Length > MaxPacket) throw new InvalidDataException("Invalid packet size");
        byte[] header = new[] { (byte)bytes.Length, (byte)(bytes.Length >> 8), (byte)(bytes.Length >> 16), (byte)(bytes.Length >> 24) };
        await stream.WriteAsync(header, 0, 4, token);
        await stream.WriteAsync(bytes, 0, bytes.Length, token);
    }

    internal static async Task<byte[]> ReadFrame(Stream stream, CancellationToken token)
    {
        byte[] header = new byte[4];
        await ReadExact(stream, header, token);
        int size = header[0] | (header[1] << 8) | (header[2] << 16) | (header[3] << 24);
        if (size <= 0 || size > MaxPacket) throw new InvalidDataException("Invalid frame size");
        byte[] bytes = new byte[size];
        await ReadExact(stream, bytes, token);
        return bytes;
    }

    private static async Task ReadExact(Stream stream, byte[] bytes, CancellationToken token)
    {
        int done = 0;
        while (done < bytes.Length)
        {
            int read = await stream.ReadAsync(bytes, done, bytes.Length - done, token);
            if (read == 0) throw new EndOfStreamException();
            done += read;
        }
    }
}




