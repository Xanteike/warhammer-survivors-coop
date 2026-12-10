using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WarhammerCoop;

internal static class NetworkTests
{
    private static int _passed;
    private static void Check(bool condition, string name) { if (!condition) throw new Exception(name); _passed++; Console.WriteLine("PASS " + name); }
    private static void Reject(Action action, string name)
    { try { action(); } catch (Exception e) when (e is System.Text.Json.JsonException || e is InvalidDataException) { Check(true,name); return; } throw new Exception("Accepted invalid input: " + name); }
    private static async Task BadFrame(byte[] data, string name)
    { try { await Protocol.ReadFrame(new MemoryStream(data), CancellationToken.None); } catch (Exception e) when(e is InvalidDataException || e is EndOfStreamException) { Check(true,name);return; } throw new Exception(name); }

    public static async Task Main()
    {
        await CombatTests();
        var spriteRef=new HudSpriteReference(12,"icon","atlas",4,9,16,24,8,12,100);
        HudSpriteReference DecodeSprite(byte[] bytes){using var reader=new BinaryReader(new MemoryStream(bytes));Check(reader.ReadByte()==15,"HUD sprite reference type");return HudSpriteReference.Read(reader);}
        Check(DecodeSprite(spriteRef.Encode())==spriteRef,"Native sprite identity round trips without transmitting pixels");
        Reject(()=>DecodeSprite((spriteRef with { Width=float.NaN }).Encode()),"Invalid native sprite dimensions rejected");
        Reject(()=>DecodeSprite(spriteRef.Encode().Concat(new byte[]{1}).ToArray()),"Trailing data in native sprite reference rejected");
        ReusedSlotRealtimeTest();
        await FourPlayerTests();
        RealtimeTests();
        WorldSnapshotTests();
        TileComparisonTests();
        Check(MapRepeats.Axis(-20.48f,0,17,26,40.96f).SequenceEqual(new[]{1}),"Distant view receives recycled map beyond host pool");
        Check(MapRepeats.Axis(0,20.48f,17,26,40.96f).SequenceEqual(new[]{0}),"Original map remains at wrap seam");
        Check(MapRepeats.Axis(-20.48f,0,-48,-42,40.96f).SequenceEqual(new[]{-1}),"Negative world coordinate wrap uses floor arithmetic");
        Check(!MapRepeats.Axis(0,20.48f,21,26,0).Any(),"Finite stage never invents extra terrain");
        Check(MapRepeats.Axis(0,20.48f,-100,100,40.96f).Distinct().Count()==5,"Wide view enumerates each periodic copy once");
        foreach(int action in new[]{0,3,80,81,82,90,91,92,93,94,95})
        {var choice=ChoiceWire.ReadSelection(ChoiceWire.Selection(42,action));Check(choice.Token==42&&choice.Action==action,"Choice action "+action+" preserves offer generation");}
        Reject(()=>ChoiceWire.ReadSelection(Array.Empty<byte>()),"Empty choice rejected before reading");
        Reject(()=>ChoiceWire.ReadSelection(new byte[12]),"Truncated choice rejected");
        Reject(()=>ChoiceWire.Selection(0,0),"Unissued choice token rejected");
        Reject(()=>ChoiceWire.Selection(42,79),"Unknown choice action rejected");
        var negativeChoice=ChoiceWire.Selection(42,0);Array.Copy(BitConverter.GetBytes(-1L),0,negativeChoice,1,8);
        Reject(()=>ChoiceWire.ReadSelection(negativeChoice),"Negative received choice token rejected");
        var suggestion=ChoiceWire.ReadSuggestion(ChoiceWire.Suggestion(42,2));
        Check(suggestion.Token==42&&suggestion.Action==2,"Ally suggestion identifies displayed upgrade and generation");
        Reject(()=>ChoiceWire.ReadSelection(ChoiceWire.Suggestion(42,2)),"Suggestion cannot execute an upgrade selection");
        Reject(()=>ChoiceWire.ReadSuggestion(ChoiceWire.Selection(42,2)),"Selection cannot be treated as an ally suggestion");
        Reject(()=>ChoiceWire.Suggestion(42,90),"Ally suggestion cannot open or claim a chest");
        var hud=new HudFrame{Scene=1234,Width=2560,Height=1440,ChoiceToken=42,Owner=1};
        hud.Elements.Add(new HudElement{Id=1,Kind=0,Asset=25,X=80,Y=1300,W=64,H=64,ImageType=1,Color=0xFFFFFFFF});
        hud.Elements.Add(new HudElement{Id=2,Kind=1,Text="Болтер — ур. 3",Font="Game Font",FontSize=24,W=100,H=30,Action=2});
        hud.Elements[0].AnchorRenderer=123456;hud.Elements[0].AnchorX=-4;hud.Elements[0].AnchorY=-35;
        using(var reader=new BinaryReader(new MemoryStream(HudWire.Write(hud))))
        {reader.ReadByte();var copy=HudWire.Read(reader);Check(copy.Elements[0].AnchorRenderer==123456&&copy.Elements[0].AnchorX==-4&&copy.Elements[0].AnchorY==-35,"Health bar follows its model identifier with a fixed local offset");}
        using(var reader=new BinaryReader(new MemoryStream(HudWire.Write(hud))))
        {reader.ReadByte();var copy=HudWire.Read(reader);Check(copy.Elements[0].Asset==25&&copy.Elements[0].ImageType==1&&copy.Elements[1].Text==hud.Elements[1].Text&&copy.Elements[1].Action==2,"Native HUD sprites, Unicode labels and choice actions preserved");}
        using(var reader=new BinaryReader(new MemoryStream(HudWire.Write(hud))))
        {reader.ReadByte();var copy=HudWire.Read(reader);Check(copy.Scene==1234,"HUD belongs to the originating run");Check(copy.Owner==1&&copy.ChoiceToken==42,"HUD click belongs to the displayed owner and offer generation");}
        hud.Owner=4;
        Reject(()=>{using var reader=new BinaryReader(new MemoryStream(HudWire.Write(hud)));reader.ReadByte();HudWire.Read(reader);},"HUD cannot name a nonexistent player");
        hud.Owner=1;
        hud.Elements[0].W=float.NaN;
        Reject(()=>{using var reader=new BinaryReader(new MemoryStream(HudWire.Write(hud)));reader.ReadByte();HudWire.Read(reader);},"Nonfinite HUD geometry rejected");
        hud.Elements[0].W=64;hud.Elements[0].Mask=1;hud.Elements[0].ShowMaskGraphic=false;hud.Elements[0].Fill=.37f;hud.Elements[1].Parent=1;
        using(var reader=new BinaryReader(new MemoryStream(HudWire.Write(hud))))
        {reader.ReadByte();var copy=HudWire.Read(reader);Check(copy.Elements[0].Mask==1&&!copy.Elements[0].ShowMaskGraphic&&copy.Elements[0].Fill==.37f&&copy.Elements[1].Parent==1,"Native progress mask and child hierarchy preserved");}
        hud.Elements[0].Parent=2;
        Reject(()=>{using var reader=new BinaryReader(new MemoryStream(HudWire.Write(hud)));reader.ReadByte();HudWire.Read(reader);},"Cyclic HUD mask hierarchy rejected");
        hud.Elements[0].Parent=0;
        var reel=hud.Elements[0];reel.Kind=2;reel.Material=17;reel.UvY=.45f;reel.UvH=.2f;reel.Tween=true;
        reel.AnimationFrames=new[]{25,26};reel.AnimationFps=24;reel.AnimationPlaying=true;reel.AnimationLoop=true;
        hud.Materials.Add(new HudMaterial{Id=17,Name="Reel",Shader="Shader Graphs/Reel",Properties={new HudProperty{Name="_Speed",Kind=0,X=3},new HudProperty{Name="_Tint",Kind=1,X=1,W=.5f},new HudProperty{Name="_UV",Kind=3,Z=1,W=1}}});
        hud.Particles.Add(new HudParticle{Id=19,Path="Treasure/Burst",Seed=123,X=100,Y=200,Sx=2,Sy=2,Time=.75f});
        HudFrame ReadHud(){using var reader=new BinaryReader(new MemoryStream(HudWire.Write(hud)));reader.ReadByte();return HudWire.Read(reader);}
        hud.Paused=true;reel.Action=112;
        var effects=ReadHud();
        Check(effects.Paused&&effects.Elements[0].Action==112,"Guest pause flag and objective action survive transport");
        foreach(int action in new[]{113,114}){reel.Action=action;Check(ReadHud().Elements[0].Action==action,"Armory action survives transport");}
        reel.Action=115;Reject(()=>ReadHud(),"Unknown pause action rejected");reel.Action=-1;hud.Paused=false;
        Check(effects.Elements[0].Kind==2&&effects.Elements[0].UvY==.45f&&effects.Elements[0].UvH==.2f&&effects.Elements[0].Tween,"Raw chest reel texture coordinates and interpolation preserved");
        Check(effects.Elements[0].AnimationFrames.SequenceEqual(new[]{25,26})&&effects.Elements[0].AnimationFps==24&&effects.Elements[0].AnimationPlaying&&effects.Elements[0].AnimationLoop,"Locally animated chest sprite sequence preserved");
        Check(effects.Materials[0].Properties[1].W==.5f&&effects.Materials[0].Shader=="Shader Graphs/Reel"&&effects.Particles[0].Seed==123&&effects.Particles[0].Time==.75f,"Native shader recipe and deterministic particle playback preserved");
        reel.Material=18;Reject(()=>ReadHud(),"Unknown effect material rejected");reel.Material=17;
        reel.AnimationFrames[1]=0;Reject(()=>ReadHud(),"Invalid animation asset rejected");reel.AnimationFrames[1]=26;
        reel.AnimationFps=241;Reject(()=>ReadHud(),"Excessive local animation rate rejected");reel.AnimationFps=24;
        hud.Elements[0].Term="lang/ws_popup_accept";
        Check(ReadHud().Elements[0].Term=="lang/ws_popup_accept","HUD preserves the client localization key");
        hud.Elements[0].Arg0="12";hud.Elements[0].Arg1="14";
        Check(ReadHud().Elements[0].Arg0=="12"&&ReadHud().Elements[0].Arg1=="14","Localized format arguments survive transport");
        hud.Elements[0].Arg0=new string('x',1025);Reject(()=>ReadHud(),"Excessive localization arguments rejected");
        hud.Elements[0].Arg0="";hud.Elements[0].Arg1="";
        hud.Elements[0].Term=new string('a',1025);Reject(()=>ReadHud(),"Oversized localization key rejected");hud.Elements[0].Term="";
        hud.Materials.Add(hud.Materials[0]);Reject(()=>ReadHud(),"Duplicate shader recipe rejected");hud.Materials.RemoveAt(1);
        hud.Materials[0].Properties[0].X=float.PositiveInfinity;Reject(()=>ReadHud(),"Nonfinite shader parameter rejected");hud.Materials[0].Properties[0].X=3;
        hud.Particles.Add(hud.Particles[0]);Reject(()=>ReadHud(),"Duplicate particle playback rejected");hud.Particles.RemoveAt(1);
        hud.Particles[0].Time=-1;Reject(()=>ReadHud(),"Negative particle playback time rejected");hud.Particles[0].Time=.75f;
        hud.Elements.Add(new HudElement{Id=99,Mask=2,W=400,H=200});reel.Parent=99;reel.WordWrap=true;
        hud.Materials[0].Properties.Add(new HudProperty{Name="_MainTex",Kind=4,Asset=27});
        var clipped=ReadHud();
        Check(clipped.Elements[0].Parent==99&&clipped.Elements[2].Mask==2&&clipped.Elements[0].WordWrap,"Synthetic rectangular clip parent and native text wrapping preserved");
        Check(clipped.Materials[0].Properties.Last().Asset==27,"Generated chest texture binding preserved");
        hud.Materials[0].Properties.Last().Asset=-1;Reject(()=>ReadHud(),"Invalid shader texture asset rejected");hud.Materials[0].Properties.Last().Asset=27;
        hud.Particles[0].Material=17;hud.Particles[0].Sprites=new[]{25,26};reel.Maskable=false;
        var particleCopy=ReadHud();
        Check(particleCopy.Particles[0].Material==17&&particleCopy.Particles[0].Sprites.SequenceEqual(new[]{25,26})&&!particleCopy.Elements[0].Maskable,"Particle texture sheet and decorative clipping opt-out preserved");
        hud.Particles[0].Material=18;Reject(()=>ReadHud(),"Missing particle shader rejected");hud.Particles[0].Material=17;
        hud.Particles[0].Sprites[0]=0;Reject(()=>ReadHud(),"Invalid particle texture sheet rejected");hud.Particles[0].Sprites[0]=25;
        var original = new WireMessage { Kind="hello", Name="Игрок", Build="test", Slot=2 };
        var bytes = Protocol.Encode(original); var decoded=Protocol.Decode(bytes);
        Check(decoded.Name=="Игрок" && decoded.Slot==2 && decoded.Build=="test", "Unicode round trip");
        Reject(()=>Protocol.Decode(Array.Empty<byte>()),"Empty packet rejected");
        Reject(()=>Protocol.Decode(new byte[Protocol.MaxPacket+1]),"Oversized packet rejected before parse");
        Reject(()=>Protocol.Decode(Encoding.UTF8.GetBytes("null")),"Null message rejected");
        Reject(()=>Protocol.Decode(Encoding.UTF8.GetBytes("{}".Insert(1,"\"Protocol\":2"))),"Wrong protocol rejected");
        Reject(()=>Protocol.Encode(new WireMessage{Kind="execute"}),"Unknown message kind rejected");
        Reject(()=>Protocol.Encode(new WireMessage{Name=new string('x',65)}),"Oversized name rejected");
        Reject(()=>Protocol.Encode(new WireMessage{Text=new string('x',513)}),"Oversized text rejected");
        Reject(()=>Protocol.Decode(Encoding.UTF8.GetBytes("{\"Name\":null}")),"Null name rejected");
        Reject(()=>Protocol.Encode(new WireMessage{Slot=4}),"Invalid slot rejected");
        await BadFrame(new byte[]{0,0,0,0},"Zero frame rejected");
        await BadFrame(new byte[]{255,255,255,255},"Negative frame rejected");
        await BadFrame(new byte[]{1,64,0,0},"Oversized frame rejected");
        await BadFrame(new byte[]{3,0},"Truncated header rejected");
        await BadFrame(new byte[]{3,0,0,0,1},"Truncated body rejected");
        var stream=new FragmentedStream();
        await Protocol.WriteFrame(stream,bytes,CancellationToken.None);
        await Protocol.WriteFrame(stream,bytes,CancellationToken.None); stream.Position=0;
        Check((await Protocol.ReadFrame(stream,CancellationToken.None)).SequenceEqual(bytes),"Fragmented TCP reads reconstructed");
        Check((await Protocol.ReadFrame(stream,CancellationToken.None)).SequenceEqual(bytes),"Back-to-back frames separated");

        using var host=new LanLobby(new ConcurrentQueue<string>()); host.Host(0);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        TcpClient[] guests=new TcpClient[3];
        var slots=new int[3];
        for(int i=0;i<3;i++)
        {
            guests[i]=new TcpClient(); await guests[i].ConnectAsync("127.0.0.1",host.BoundPort,timeout.Token);
            var ns=guests[i].GetStream();
            await Protocol.WriteFrame(ns,Protocol.Encode(new WireMessage{Build=Protocol.Build}),timeout.Token);
            var welcome=Protocol.Decode(await Protocol.ReadFrame(ns,timeout.Token));
            Check(welcome.Kind=="welcome", "LAN guest "+(i+1)+" handshake");slots[i]=welcome.Slot;
        }
        Check(slots.Distinct().Count()==3 && slots.All(s=>s>0&&s<4),"Guests receive distinct slots");
        using(var full=new TcpClient())
        {
            await full.ConnectAsync("127.0.0.1",host.BoundPort,timeout.Token);
            var b=new byte[1];
            Check(await full.GetStream().ReadAsync(b,timeout.Token)==0,"Fourth guest rejected");
        }
        foreach(var c in guests)c.Dispose();
        using var host2=new LanLobby(new ConcurrentQueue<string>()); host2.Host(0);
        using(var bad=new TcpClient())
        {
            await bad.ConnectAsync("127.0.0.1",host2.BoundPort,timeout.Token);
            await Protocol.WriteFrame(bad.GetStream(),Protocol.Encode(new WireMessage{Build="wrong"}),timeout.Token);
            Check(await bad.GetStream().ReadAsync(new byte[1],timeout.Token)==0,"Mismatched game build disconnected");
        }
        int port=host2.BoundPort;host2.Dispose();
        using(var rebound=new LanLobby(new ConcurrentQueue<string>())) { rebound.Host(port);Check(rebound.BoundPort==port,"Server socket released on shutdown"); }
        string testRoot=Path.Combine(AppContext.BaseDirectory,"campaign-tests-"+Guid.NewGuid().ToString("N"));
        string canonical=Path.Combine(testRoot,"host");Directory.CreateDirectory(canonical);
        string campaignId=Guid.NewGuid().ToString("N");
        File.WriteAllText(Path.Combine(canonical,"campaign.json"),"{\"id\":\""+campaignId+"\"}");
        byte[] save=Enumerable.Range(0,50000).Select(i=>(byte)(i%251)).ToArray();
        File.WriteAllBytes(Path.Combine(canonical,"SaveData.sav"),save);
        var publisher=new CampaignTransfer(canonical,true);
        string previous="";var chunks=publisher.Capture(ref previous);
        Check(chunks.Count>1,"Large saves split into bounded chunks");
        string? replica=null;
        var receiver=new CampaignTransfer(Path.Combine(testRoot,"replicas"),false,p=>replica=p);
        foreach(var chunk in chunks)receiver.Accept(Protocol.Decode(Protocol.Encode(chunk)));
        Check(replica!=null && File.ReadAllBytes(Path.Combine(replica,"SaveData.sav")).SequenceEqual(save),"Campaign reconstructed byte-for-byte");
        Check(publisher.Capture(ref previous).Count==0,"Unchanged saves are not resent");
        Reject(()=>new CampaignTransfer(Path.Combine(testRoot,"bad-order"),false).Accept(chunks[1]),"Out-of-order save rejected");
        var badChunk=Protocol.Decode(Protocol.Encode(chunks[0]));badChunk.CampaignId="../escape";
        Reject(()=>receiver.Accept(badChunk),"Campaign path traversal rejected");
        var badReceiver=new CampaignTransfer(Path.Combine(testRoot,"bad-hash"),false);
        Reject(()=>{foreach(var m in chunks){var altered=Protocol.Decode(Protocol.Encode(m));altered.SnapshotHash=new string('0',64);badReceiver.Accept(altered);}},"Corrupt campaign rejected before replacing a save");
        try{publisher.Accept(chunks[0]);throw new Exception("Host accepted guest write");}
        catch(InvalidOperationException){Check(true,"Host refuses guest campaign writes");}
        var first=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);int arrivals=0;
        using var campaignHost=new LanLobby(new ConcurrentQueue<string>(),publisher);campaignHost.Host(0);
        using var campaignGuest=new LanLobby(new ConcurrentQueue<string>(),new CampaignTransfer(Path.Combine(testRoot,"network-replica"),false,
            p=>{if(Interlocked.Increment(ref arrivals)==1)first.TrySetResult(p);else second.TrySetResult(p);}));
        campaignGuest.Join("127.0.0.1",campaignHost.BoundPort);
        string received=await first.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Check(File.ReadAllBytes(Path.Combine(received,"SaveData.sav")).SequenceEqual(save),"Live LAN client receives host campaign");
        byte[] updated=save.Concat(new byte[]{42}).ToArray();
        string temporary=Path.Combine(canonical,"next.tmp");File.WriteAllBytes(temporary,updated);File.Move(temporary,Path.Combine(canonical,"SaveData.sav"),true);
        received=await second.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Check(File.ReadAllBytes(Path.Combine(received,"SaveData.sav")).SequenceEqual(updated),"Live LAN campaign updates after host save");
        Check(File.ReadAllBytes(Path.Combine(canonical,"SaveData.sav")).SequenceEqual(updated),"Guest synchronization does not overwrite host authority");
        Console.WriteLine("RESULT: "+_passed+" checks passed");
    }
    private static void WorldSnapshotTests()
    {
        var frame=new CombatFrame{Scene=55,Tick=12,Ortho=2.28f,Enemies=9000,Phase="Playing"};
        frame.Players.Add(new PlayerState{Slot=0,Hp=80,MaxHp=120});
        var sprites=new[]{
            new WorldSprite(new RenderState{Id=1},-1,-1,1,1,false),
            new WorldSprite(new RenderState{Id=2},99,-1,101,1,false),
            new WorldSprite(new RenderState{Id=3,X=20},3,-1,30,1,false),
            new WorldSprite(new RenderState{Id=4,X=500},499,-1,501,1,true)};
        var first=WorldSnapshot.ForPeer(frame,sprites,0,0,4,3);
        var second=WorldSnapshot.ForPeer(frame,sprites,100,0,4,3);
        Check(first.Sprites.Select(s=>s.Id).SequenceEqual(new long[]{1,3,4})&&second.Sprites.Select(s=>s.Id).SequenceEqual(new long[]{2,4}),"Separated guests receive their own area; large off-centre effects intersect viewport; hero anchors survive culling");
        Check(first.Players[0].Hp==80&&first.Enemies==9000&&frame.Sprites.Count==0,"Viewport filtering preserves authoritative health, global enemy count and source frame");
        var random=new Random(4321);var dense=new System.Collections.Generic.List<WorldSprite>();
        for(int i=0;i<12000;i++)
        {
            float x=(float)random.NextDouble()*8-4,y=(float)random.NextDouble()*6-3;
            var state=new RenderState{Id=i+1,Asset=random.Next(1,100000),X=x,Y=y,Z=(float)random.NextDouble(),Sx=(float)random.NextDouble(),Sy=(float)random.NextDouble(),Angle=(float)random.NextDouble()*360,Color=(uint)random.NextInt64(0,uint.MaxValue),Width=1,Height=1};
            dense.Add(new WorldSprite(state,x-.1f,y-.1f,x+.1f,y+.1f,i>=11996));
        }
        var limited=WorldSnapshot.ForPeer(frame,dense,0,0,4,3);
        Check(limited.Sprites.Count==WorldSnapshot.MaxSprites&&limited.Sprites.Count(s=>s.Id>=11997)==4,"Dense snapshot keeps all four hero anchors within a fixed rendering budget");
        var raw=CombatWire.Frame(limited);var encoded=RealtimeWire.Encode(1,raw);var receiver=new RealtimeWire.Receiver();byte[]? restored=null;
        foreach(var datagram in encoded.AsEnumerable().Reverse())restored=receiver.Accept(datagram)??restored;
        using var reader=new BinaryReader(new MemoryStream(restored!));reader.ReadByte();
        Check(raw.Length<RealtimeWire.MaxEncoded&&CombatWire.ReadFrame(reader).Sprites.Count==WorldSnapshot.MaxSprites,"Dense randomized world fits realtime transport and reassembles in reverse order");
        Check(limited.Sprites.Select(s=>s.Id).SequenceEqual(WorldSnapshot.ForPeer(frame,dense,0,0,4,3).Sprites.Select(s=>s.Id)),"Saturated world selection is deterministic to avoid alternating render ghosts");
    }

    private static void RealtimeTests()
    {
        var random=new Random(42);var payload=new byte[18000];random.NextBytes(payload);payload[0]=3;
        var fragments=RealtimeWire.Encode(100,payload);var receiver=new RealtimeWire.Receiver();byte[]? result=null;
        foreach(var datagram in fragments.AsEnumerable().Reverse())result=receiver.Accept(datagram)??result;
        Check(fragments.All(x=>x.Length<=1200)&&result!=null&&result.SequenceEqual(payload),"Steam realtime fragments fit MTU and reassemble out of order");
        Check(receiver.Accept(fragments[0])==null,"Duplicate delivered snapshot ignored");
        foreach(var datagram in RealtimeWire.Encode(99,new byte[]{3,1}))Check(receiver.Accept(datagram)==null,"Delayed older snapshot cannot rewind world");
        var loss=new RealtimeWire.Receiver();loss.Accept(fragments[0]);
        byte[]? latest=null;foreach(var datagram in RealtimeWire.Encode(101,new byte[]{3,7}))latest=loss.Accept(datagram)??latest;
        Check(latest!=null&&latest.SequenceEqual(new byte[]{3,7}),"Missing old fragment does not stall newer world");
        Check(loss.Accept(fragments[1])==null,"Late incomplete world discarded after newer delivery");
        var overlap=new RealtimeWire.Receiver();overlap.Accept(fragments[0]);
        byte[]? input=null;foreach(var datagram in RealtimeWire.Encode(102,CombatWire.Input(1,0)))input=overlap.Accept(datagram)??input;
        Check(input!=null&&input[0]==1,"Movement input is independent of incomplete world snapshot");
        var interleaved=new RealtimeWire.Receiver();
        var nextPayload=payload.ToArray();nextPayload[1]^=0x7F;
        var nextFragments=RealtimeWire.Encode(101,nextPayload);
        byte[]? firstComplete=null,secondComplete=null;
        for(int i=0;i<fragments.Count;i++)
        {
            firstComplete=interleaved.Accept(fragments[i])??firstComplete;
            secondComplete=interleaved.Accept(nextFragments[i])??secondComplete;
        }
        Check(firstComplete!=null&&firstComplete.SequenceEqual(payload)&&secondComplete!=null&&secondComplete.SequenceEqual(nextPayload),"Interleaved adjacent world fragments both complete under jitter");
        Check(interleaved.Accept(fragments[0])==null,"Completed newer world prevents rewind after interleaved delivery");
        var bounded=new RealtimeWire.Receiver();
        bounded.Accept(fragments[0]);
        var windows=Enumerable.Range(101,8).Select(s=>RealtimeWire.Encode(s,payload)).ToArray();
        foreach(var pending in windows)bounded.Accept(pending[0]);
        byte[]? evicted=null;foreach(var packet in fragments.Skip(1))evicted=bounded.Accept(packet)??evicted;
        Check(evicted==null,"Assembly window evicts abandoned old world under sustained loss");
        byte[]? recent=null;foreach(var packet in windows.Last().Skip(1))recent=bounded.Accept(packet)??recent;
        Check(recent!=null&&recent.SequenceEqual(payload),"Newest world completes despite bounded abandoned assemblies");
        Reject(()=>receiver.Accept(new byte[24]),"Truncated realtime header rejected");
        var invalid=fragments[0].ToArray();invalid[13]=255;invalid[14]=255;
        Reject(()=>receiver.Accept(invalid),"Out of bounds realtime fragment index rejected");
        var oversized=fragments[0].ToArray();Array.Copy(BitConverter.GetBytes(RealtimeWire.MaxRaw+1),0,oversized,17,4);
        Reject(()=>receiver.Accept(oversized),"Realtime decompression allocation bounded");
        Reject(()=>PacketCompression.Expand(PacketCompression.Compress(new byte[20]),5,100),"Decompression beyond advertised size rejected");
        Reject(()=>PacketCompression.Expand(PacketCompression.Compress(new byte[5]),20,100),"Short compressed output rejected");
        var compressible=new WireMessage{Kind="status",Text=new string('A',500)};
        var encoded=Protocol.Encode(compressible);
        Check(encoded.Length<150&&Protocol.Decode(encoded).Text==compressible.Text,"Compressed reliable envelope cuts repeated text bandwidth");
        var channel=new CombatChannel(true);channel.Register(1);channel.Send(1,new byte[]{3,1},true);channel.Send(1,new byte[]{8,1},true);
        Check(channel.TakeRealtime(1).Single()[0]==3&&channel.Drain(1).Single().Kind=="combat","Steam disposable world bypasses reliable HUD while LAN framing remains available");
    }

    private static async Task CombatTests()
    {
        var hostPick=new CombatChannel(true){PickRound=31,PickSilo=1,Catalog=new[]{5000,5003,5001},PickRoster=new[]{5000,5001}};
        var guestPick=new CombatChannel(false);guestPick.Register(0);hostPick.Register(1);
        using(var reader=new System.IO.BinaryReader(new System.IO.MemoryStream(hostPick.OfferPick()))){reader.ReadByte();guestPick.ReadPickOffer(reader);}
        Check(guestPick.PickRound==31&&guestPick.PickRoster.SequenceEqual(hostPick.PickRoster),"Guest receives current host roster");
        void Choose(int id){guestPick.ChooseHero(id);foreach(var part in guestPick.Drain(0))hostPick.Accept(1,part);foreach(var command in hostPick.TakeIncoming())hostPick.ReceivePick(1,command.Bytes);}
        Check(guestPick.Catalog.SequenceEqual(hostPick.Catalog)&&guestPick.PickSilo==1,"Host transmits locked and open cards in native order");
        Choose(5003);Check(hostPick.ConfirmedPicks.Count==0,"Displayed locked hero cannot confirm");
        Choose(5100);Check(hostPick.ConfirmedPicks.Count==0,"Unavailable hero cannot confirm");
        Choose(5001);Check(hostPick.HeroFor(1)==5001&&hostPick.ConfirmedPicks[1]==hostPick.Generation(1),"Explicit guest selection confirms their slot");
        hostPick.PickRound++;hostPick.ConfirmedPicks.Clear();Choose(5000);
        Check(hostPick.ConfirmedPicks.Count==0,"Previous run choice cannot confirm a new mission");
        guestPick.PickRound++;Choose(5000);hostPick.Remove(1);hostPick.Register(1);
        Check(hostPick.ConfirmedPicks[1]!=hostPick.Generation(1),"Reconnected guest must confirm the new slot generation");
        var digit=new RenderState{Id=77,Flip=32,Color=0xff121212,DigitBR=0xff654321,DigitTL=0xffcd4532,DigitTR=0xabcd1133};
        using(var digits=new BinaryReader(new MemoryStream(CombatWire.Map(9,new System.Collections.Generic.List<RenderState>{digit})))){
            digits.ReadByte();digits.ReadInt64();
            Check(CombatWire.ReadSprites(digits).Single().Equals(digit),"All four damage glyph corner colours survive transmission");
        }        var burst=new CombatChannel(false);burst.Register(0);
        for(int i=0;i<10000;i++)
        {burst.OfferRealtime(0,CombatWire.Input(i%2,0));burst.OfferRealtime(0,new byte[]{3,(byte)i});burst.OfferRealtime(0,new byte[]{9,1});}
        Check(burst.IncomingCount==3,"Ten thousand received snapshot bursts retain only three latest states");
        var fresh=burst.TakeIncoming();
        Check(fresh.Count==3&&fresh.Single(p=>p.Bytes[0]==3).Bytes[1]==(byte)(9999%256)&&burst.IncomingCount==0,"Burst receiver applies newest world without replaying stale history");
        Reject(()=>burst.OfferRealtime(0,new byte[]{7}),"Reliable end command cannot enter disposable receive channel");
        burst.OfferRealtime(0,new byte[]{3,1});burst.Remove(0);burst.Register(0);
        Check(burst.TakeIncoming().Count==0,"Reconnect discards old-generation realtime state");
        var oldSender=new CombatChannel(true);oldSender.Register(1);oldSender.Send(1,new byte[]{7,1});
        foreach(var part in oldSender.Drain(1))burst.Accept(0,part);
        burst.Remove(0);burst.Register(0);
        Check(burst.TakeIncoming().Count==0,"Reconnect discards queued reliable commands from previous connection");
        var priority=new CombatChannel(true);priority.Register(1);
        var priorityReceiver=new CombatChannel(false);priorityReceiver.Register(0);
        for(int i=0;i<40;i++)priority.Send(1,new byte[]{2,(byte)i});
        priority.Send(1,CombatWire.End(42));
        foreach(var part in priority.Drain(1,1))priorityReceiver.Accept(0,part);
        Check(priorityReceiver.Incoming.TryDequeue(out var ending)&&ending.Bytes.SequenceEqual(CombatWire.End(42)),"Run end bypasses resources that have not started sending");
        Reject(()=>CombatWire.ReadInput(CombatWire.Input(float.NaN,0)),"Nonfinite combat input rejected");
        Reject(()=>CombatWire.ReadInput(CombatWire.Input(1,1)),"Excessive movement input rejected");
        Check(CombatWire.ReadInput(CombatWire.Input(.6f,.8f)).Y==.8f,"Normalized movement preserved");
        var source=new CombatChannel(true);source.Register(1);
        var target=new CombatChannel(false);target.Register(0);
        byte[] asset=Enumerable.Range(0,65537).Select(i=>(byte)(i%253)).ToArray();
        source.Send(1,asset);
        foreach(var fragment in source.Drain(1,100))target.Accept(0,Protocol.Decode(Protocol.Encode(fragment)));
        Check(target.Incoming.TryDequeue(out var received)&&received.Bytes.SequenceEqual(asset),"Combat asset fragmented and reconstructed");
        source.Send(1,new byte[]{3,1},true);source.Send(1,new byte[]{3,2},true);
        foreach(var fragment in source.Drain(1))target.Accept(0,fragment);
        Check(target.TakeIncoming().Single().Bytes.SequenceEqual(new byte[]{3,2})&&target.IncomingCount==0,"Stale world frames replaced before transmission");
        var busy=new CombatChannel(true);busy.Register(1);
        var receiver=new CombatChannel(false);receiver.Register(0);
        for(int i=0;i<40;i++)busy.Send(1,new byte[]{2,(byte)i});
        busy.Send(1,new byte[]{3,1},true);busy.Send(1,new byte[]{8,1},true);
        busy.Send(1,new byte[]{3,2},true);busy.Send(1,new byte[]{8,2},true);
        foreach(var fragment in busy.Drain(1,4))receiver.Accept(0,fragment);
        var delivered=receiver.TakeIncoming();
        Check(delivered.Count==4&&delivered.Any(p=>p.Bytes.SequenceEqual(new byte[]{3,2})),"World snapshot bypasses continuous bulk asset queue");
        Check(delivered.Any(p=>p.Bytes.SequenceEqual(new byte[]{8,2})),"HUD and world retain independent latest snapshots");
        var partial=new CombatChannel(true);partial.Register(1);
        var assembled=new CombatChannel(false);assembled.Register(0);
        partial.Send(1,asset);
        foreach(var fragment in partial.Drain(1,1))assembled.Accept(0,fragment);
        partial.Send(1,new byte[]{3,9},true);
        foreach(var fragment in partial.Drain(1,100))assembled.Accept(0,fragment);
        var assembledPackets=assembled.TakeIncoming();
        Check(assembledPackets.Count==2&&assembledPackets.Any(p=>p.Bytes.SequenceEqual(asset))&&assembledPackets.Any(p=>p.Bytes[0]==3),"Live snapshots do not interrupt asset fragment assembly");
        var interrupted=new CombatChannel(true);interrupted.Register(1);
        var interruptionReceiver=new CombatChannel(false);interruptionReceiver.Register(0);
        interrupted.Send(1,asset);
        foreach(var fragment in interrupted.Drain(1,1))interruptionReceiver.Accept(0,fragment);
        interrupted.Send(1,new byte[]{2,77});interrupted.Send(1,CombatWire.End(43));
        foreach(var fragment in interrupted.Drain(1,17))interruptionReceiver.Accept(0,fragment);
        var ordered=interruptionReceiver.TakeIncoming();
        Check(ordered.Count==2&&ordered[0].Bytes.SequenceEqual(asset)&&ordered[1].Bytes.SequenceEqual(CombatWire.End(43)),"Control waits for in-flight resource fragments then precedes the next resource");
        source.Send(1,asset);var fragments=source.Drain(1,100);
        Reject(()=>target.Accept(0,fragments[1]),"Out of sequence combat fragment rejected");
        var state=new CombatFrame{Scene=42,Tick=20,Ortho=2.28f,ScriptedCamera=true,CameraX=12,CameraY=-8,Elapsed=120,Phase="Paused"};
        state.Players.Add(new PlayerState{Slot=0,Level=2,X=5,Y=6,Hp=90,MaxHp=120});
        state.Players.Add(new PlayerState{Slot=1,Renderer=-197,Level=2,X=-2,Y=9,Hp=65,MaxHp=140,Dead=true,ReviveProgress=.75f});
        state.Sprites.Add(new RenderState{Id=99,Asset=6,Effect=-19,Outline=0xffff11ff,OutlineWidth=2,Tint=0xff223344,TintStrength=.3f,X=4,Y=-3,Sx=1,Sy=1,Color=0xFFFFFFFF,DrawMode=1,Width=.3f,Height=.05f});
        using(var reader=new BinaryReader(new MemoryStream(CombatWire.Frame(state))))
        {reader.ReadByte();var copy=CombatWire.ReadFrame(reader);Check(copy.Sprites[0].Effect==-19&&copy.Sprites[0].Outline==0xffff11ff&&copy.Sprites[0].OutlineWidth==2&&copy.Sprites[0].Tint==0xff223344&&copy.Sprites[0].TintStrength==.3f,"Special renderer properties round trip");Check(copy.ScriptedCamera&&copy.CameraX==12&&copy.CameraY==-8,"Scripted camera centre survives transport");Check(copy.Players.Count==2&&copy.Players[0].Hp==90&&copy.Players[1].Hp==65&&copy.Sprites[0].Id==99&&copy.Phase=="Paused","Independent player states and world snapshot preserved");Check(copy.Players[1].Renderer==state.Players[1].Renderer,"Guest renderer identity survives snapshot");Check(copy.Players[1].Dead&&copy.Players[1].ReviveProgress==.75f,"Authoritative downed state and revival progress preserved");Check(copy.Sprites[0].DrawMode==1&&copy.Sprites[0].Width==.3f&&copy.Sprites[0].Height==.05f,"Sliced world sprite dimensions preserved");}
        var tilted=state.Sprites[0];tilted.Pitch=15;tilted.Yaw=28;tilted.DepthScaleDelta=7.75f;state.Sprites[0]=tilted;
        using(var reader=new BinaryReader(new MemoryStream(CombatWire.Frame(state)))){reader.ReadByte();var effect=CombatWire.ReadFrame(reader).Sprites[0];Check(effect.Equals(tilted),"Native effect tilt and depth survive the world snapshot");}
        state.CameraZ=-12.5f;
        var warning=new GroundWarning(100,2,-2,3,1,6,12,92,2,3,1,0xaabb7711,.35f,4,0,1991);
        state.Warnings.Add(warning);
        var warningFrame=WorldSnapshot.ForPeer(state,Array.Empty<WorldSprite>(),0,0,3,2);
        using(var reader=new BinaryReader(new MemoryStream(CombatWire.Frame(warningFrame)))){reader.ReadByte();Check(CombatWire.ReadFrame(reader).CameraZ==-12.5f,"Guest camera uses host depth for world-space shaders");}
        using(var reader=new BinaryReader(new MemoryStream(CombatWire.Frame(warningFrame)))){
            reader.ReadByte();Check(CombatWire.ReadFrame(reader).Warnings.Single()==warning,"Ground warning shape, placement, pulse, length and order reach the peer");
        }
        var sample=new ParticleSample(1,-2,3,4,5,6,.1f,.2f,.3f,2,3,4,.5f,1,0xabcd0123,177);
        state.Sprites.Add(new RenderState{Id=201,Effect=201,DrawMode=3,Width=.2f,Height=1,Color=733,Particles=new[]{sample}});
        using(var reader=new BinaryReader(new MemoryStream(CombatWire.Frame(state)))){
            reader.ReadByte();var emitter=CombatWire.ReadFrame(reader).Sprites[1];
            Check(emitter.Color==733&&emitter.Particles?.Single()==sample,"Native particle position, lifetime, color and seed survive replication");
        }
        var denseFlame=Enumerable.Range(0,128).Select(i=>sample with { Seed=(uint)i }).ToArray();
        state.Sprites[1]=new RenderState{Id=201,Effect=201,DrawMode=3,Particles=denseFlame};
        using(var reader=new BinaryReader(new MemoryStream(CombatWire.Frame(state)))){
            reader.ReadByte();var decoded=CombatWire.ReadFrame(reader).Sprites[1].Particles;
            Check(decoded!=null&&denseFlame.SequenceEqual(decoded),"Dense flame preserves all 128 authoritative particles and their order");
        }
        state.Sprites[1]=new RenderState{Id=202,Asset=33,DrawMode=4,Flip=128,Color=0xff41afff};
        using(var reader=new BinaryReader(new MemoryStream(CombatWire.Frame(state)))){
            reader.ReadByte();var flame=CombatWire.ReadFrame(reader).Sprites[1];
            Check(flame.DrawMode==4&&flame.Asset==33&&flame.Flip==128,"Flame sprite channel preserves its texture and rendering mode");
        }
        var meshVertices=Enumerable.Range(0,4).Select(i=>new FlameVertex(i,-i,0,i%2,i/2,0xee447722)).ToArray();
        ushort[] meshTriangles={0,2,1,1,2,3};
        state.Sprites[1]=new RenderState{Id=210,Asset=34,DrawMode=5,Vertices=meshVertices,Indices=meshTriangles};
        using(var reader=new BinaryReader(new MemoryStream(CombatWire.Frame(state)))){
            reader.ReadByte();var fire=CombatWire.ReadFrame(reader).Sprites[1];
            Check(meshVertices.SequenceEqual(fire.Vertices!)&&meshTriangles.SequenceEqual(fire.Indices!), "Native flame triangles, atlas coordinates and vertex colours round trip");
        }
        foreach(byte mode in new byte[]{0,1,2}){
            byte[] data={91,92,93};
            using var reader=new BinaryReader(new MemoryStream(CombatWire.Asset(10,32,.5f,.5f,data,filter:mode)));
            reader.ReadByte();reader.ReadInt32();for(int i=0;i<7;i++)reader.ReadSingle();
            Check(reader.ReadByte()==mode&&reader.ReadBytes(sizeof(int)).SequenceEqual(BitConverter.GetBytes(data.Length))&&reader.ReadBytes(data.Length).SequenceEqual(data),"Texture filter "+mode+" preserves PNG framing");
        }
        var hostChannel=new CombatChannel(true);var guestChannel=new CombatChannel(false){LocalHeroChoice=5004};
        using var host=new LanLobby(new ConcurrentQueue<string>(),null,hostChannel);host.Host(0);
        using var guest=new LanLobby(new ConcurrentQueue<string>(),null,guestChannel);guest.Join("127.0.0.1",host.BoundPort);
        var until=DateTime.UtcNow.AddSeconds(8);
        while(guestChannel.LocalSlot==0&&DateTime.UtcNow<until)await Task.Delay(20);
        Check(guestChannel.LocalSlot==1&&hostChannel.Peers.Contains(1),"Combat peers registered over LAN");
        Check(hostChannel.HeroFor(1)==5004&&hostChannel.IdentityFor(1)==guestChannel.LocalIdentity,"LAN host receives selected hero and reconnect identity");
        guestChannel.Send(0,CombatWire.Input(0,1),true);
        while(hostChannel.IncomingCount==0&&DateTime.UtcNow<until)await Task.Delay(20);
        Check(hostChannel.TakeIncoming().Any(input=>input.Peer==1&&CombatWire.ReadInput(input.Bytes).Y==1),"Guest movement reaches authoritative host");
        hostChannel.Send(1,asset);hostChannel.Send(1,CombatWire.Frame(state),true);
        while(guestChannel.IncomingCount<2&&DateTime.UtcNow<until)await Task.Delay(20);
        var packets=guestChannel.TakeIncoming();
        Check(packets.Count==2&&packets.Any(p=>p.Bytes.SequenceEqual(asset))&&packets.Any(p=>p.Bytes.SequenceEqual(CombatWire.Frame(state))),"Live LAN delivers complete asset and current combat state without ordering dependency");
        guest.Dispose();
        while(hostChannel.Peers.Length!=0&&DateTime.UtcNow<until)await Task.Delay(20);
        Check(hostChannel.Peers.Length==0,"Combat slot released on disconnect");
        long generation=source.Generation(1);source.Remove(1);source.Register(1);
        Check(source.Generation(1)>generation,"Reused player slot gets a new connection generation");
        using var nextGuest=new LanLobby(new ConcurrentQueue<string>(),null,new CombatChannel(false));
        nextGuest.Join("127.0.0.1",host.BoundPort);
        until=DateTime.UtcNow.AddSeconds(5);while(hostChannel.Peers.Length==0&&DateTime.UtcNow<until)await Task.Delay(20);
        Check(hostChannel.Peers.SequenceEqual(new[]{1}),"Disconnected slot can be rejoined");
        var disconnectChannel=new CombatChannel(false);
        using var disconnectHost=new LanLobby(new ConcurrentQueue<string>(),null,new CombatChannel(true));disconnectHost.Host(0);
        using var disconnectGuest=new LanLobby(new ConcurrentQueue<string>(),null,disconnectChannel);disconnectGuest.Join("127.0.0.1",disconnectHost.BoundPort);
        until=DateTime.UtcNow.AddSeconds(5);while(disconnectChannel.LocalSlot==0&&DateTime.UtcNow<until)await Task.Delay(20);
        Check(disconnectChannel.Peers.Contains(0),"Client registers host before activating local slot");
        disconnectHost.Dispose();
        until=DateTime.UtcNow.AddSeconds(5);while(disconnectChannel.Peers.Length!=0&&DateTime.UtcNow<until)await Task.Delay(20);
        Check(disconnectChannel.Peers.Length==0,"Client combat transport closes when host disconnects");
    }

    private static void TileComparisonTests()
    {
        RenderState original=default;
        Check(original.Equals(default(RenderState)),"Unchanged map tile has no delta");
        foreach(var field in typeof(RenderState).GetFields(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic))
        {
            object changed=original;
            field.SetValue(changed,field.FieldType.IsArray?Array.CreateInstance(field.FieldType.GetElementType()!,1):Convert.ChangeType(1,field.FieldType));
            Check(!original.Equals((RenderState)changed),"Map delta includes "+field.Name);
        }
        // Exercise the same strongly typed comparison used in the map send loop.
        var tiles=new RenderState[4096];
        long before=GC.GetAllocatedBytesForCurrentThread();
        int equal=0;
        foreach(var tile in tiles)if(tile.Equals(original))equal++;
        long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
        Check(equal==tiles.Length&&allocated==0,"Comparing 4096 unchanged tiles allocates zero managed bytes");
    }
    private static void ReusedSlotRealtimeTest()
    {
        var channel=new CombatChannel(true);channel.Register(1);
        long oldGeneration=channel.Generation(1);
        channel.Remove(1);channel.Register(1);
        long newGeneration=channel.Generation(1);
        var offer=typeof(CombatChannel).GetMethod("OfferRealtime",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,null,new[]{typeof(int),typeof(long),typeof(byte[])},null)!;
        offer.Invoke(channel,new object[]{1,newGeneration,new byte[]{1,42}});
        offer.Invoke(channel,new object[]{1,oldGeneration,new byte[]{1,9}});
        var packets=channel.TakeIncoming();
        Check(packets.Count==1&&packets[0].Bytes[1]==42,"Late previous connection cannot overwrite replacement player's input");
        offer.Invoke(channel,new object[]{1,oldGeneration,new byte[]{3,9}});
        Check(channel.TakeIncoming().Count==0,"Old connection snapshot is discarded when no replacement snapshot exists");
    }

    private static async Task FourPlayerTests()
    {
        var server=new CombatChannel(true);
        using var host=new LanLobby(new ConcurrentQueue<string>(),null,server);host.Host(0);
        var channels=Enumerable.Range(0,3).Select(_=>new CombatChannel(false)).ToArray();
        var clients=channels.Select(c=>new LanLobby(new ConcurrentQueue<string>(),null,c)).ToArray();
        try
        {
            foreach(var client in clients)client.Join("127.0.0.1",host.BoundPort);
            var until=DateTime.UtcNow.AddSeconds(8);
            while((server.Peers.Length<3||channels.Any(c=>c.LocalSlot==0))&&DateTime.UtcNow<until)await Task.Delay(20);
            Check(server.Peers.OrderBy(p=>p).SequenceEqual(new[]{1,2,3})&&channels.Select(c=>c.LocalSlot).Distinct().Count()==3,"Four-player session assigns three independent guest identities");
            foreach(var c in channels)
            {c.Send(0,CombatWire.Input(c.LocalSlot/4f,0),true);c.Send(0,ChoiceWire.Suggestion(77,c.LocalSlot));}
            while(server.IncomingCount<6&&DateTime.UtcNow<until)await Task.Delay(20);
            var packets=server.TakeIncoming();
            Check(channels.All(c=>packets.Any(p=>p.Peer==c.LocalSlot&&p.Bytes[0]==1&&CombatWire.ReadInput(p.Bytes).X==c.LocalSlot/4f)),"Simultaneous movement stays bound to each of three guest slots");
            Check(channels.All(c=>packets.Any(p=>p.Peer==c.LocalSlot&&p.Bytes[0]==14&&ChoiceWire.ReadSuggestion(p.Bytes).Action==c.LocalSlot)),"Three simultaneous recommendations retain each sender and card");
            foreach(var c in channels)
            {
                var world=new CombatFrame{Scene=7,Tick=c.LocalSlot,Ortho=2};
                for(int slot=0;slot<4;slot++)world.Players.Add(new PlayerState{Slot=slot,Hp=120-slot*10,MaxHp=120});
                server.Send(c.LocalSlot,CombatWire.Frame(world),true);
            }
            while(channels.Any(c=>c.IncomingCount==0)&&DateTime.UtcNow<until)await Task.Delay(20);
            Check(channels.All(c=>c.TakeIncoming().Any(p=>
            {if(p.Bytes[0]!=3)return false;using var r=new BinaryReader(new MemoryStream(p.Bytes));r.ReadByte();var f=CombatWire.ReadFrame(r);return f.Tick==c.LocalSlot&&f.Players.Count==4&&f.Players[3].Hp==90;})),"Every guest receives all four health states on its own connection");
        }
        finally{foreach(var client in clients)client.Dispose();}
    }

    private sealed class FragmentedStream : MemoryStream
    {
        public override Task<int> ReadAsync(byte[] b,int o,int c,CancellationToken t) => base.ReadAsync(b,o,Math.Min(c,1),t);
    }
}



