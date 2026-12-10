using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Steamworks;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace WarhammerCoop;

internal sealed class SteamLobby : IDisposable
{
    private const int Channel = 47;
    private const int RealtimeChannel=48;
    private long _sequence=DateTime.UtcNow.Ticks;
    private readonly Dictionary<ulong,RealtimeWire.Receiver> _realtime=new();
    private readonly Dictionary<ulong,Queue<WireMessage>> _combatPending=new();
    private readonly Dictionary<ulong,long> _pingOutstanding=new();
    private readonly Dictionary<ulong,double> _rtt=new();
    private readonly Dictionary<ulong,DateTime> _rttSeen=new();
    private DateTime _nextPacketWarning;
    private DateTime _nextPing,_nextNetworkAudit;
    private long _sentRealtimeBytes,_sentRealtimeRaw;
    private const string Build = Protocol.Build;
    private readonly CampaignTransfer? _campaign;
    private readonly CombatChannel? _combat;
    private readonly Dictionary<ulong,int> _slots=new();
    private readonly Queue<(ulong Peer,WireMessage Message)> _outgoing=new();
    private readonly Dictionary<ulong,string> _campaignHashes=new();
    private DateTime _lastCampaignPoll;
    private readonly ConcurrentQueue<string> _events;
    private readonly HashSet<ulong> _members = new();
    private readonly HashSet<ulong> _greeted = new();
    private CSteamID _lobby;
    private SteamAPICall_t _pending;
    private CallResult<LobbyCreated_t>? _created;
    private CallResult<LobbyEnter_t>? _entered;
    private int _pendingKind;
    private DateTime _deadline;
    private DateTime _lastPoll;
    private bool _host;
    private bool _disposed;
    private ulong _owner;
    private DateTime _connectionDeadline;
    internal string Code => _lobby.m_SteamID == 0 ? "" : _lobby.m_SteamID.ToString();

    internal SteamLobby(ConcurrentQueue<string> events,CampaignTransfer? campaign=null,CombatChannel? combat=null) { _events = events;_campaign=campaign;_combat=combat; }

    private static void EnsureSteam()
    {
        if (!SteamUser.BLoggedOn()) throw new InvalidOperationException("Войдите в Steam и запустите игру из своей библиотеки.");
        uint app = SteamUtils.GetAppID().m_AppId;
        if (app != 3669620) throw new InvalidOperationException("Steam запущен в контексте другого приложения: " + app + ". Для этого режима нужен Warhammer Survivors в Steam.");
    }

    internal void Host()
    {
        EnsureSteam(); _host = true;
        _created = CallResult<LobbyCreated_t>.Create((CallResult<LobbyCreated_t>.APIDispatchDelegate)
            ((LobbyCreated_t data, bool failed) => Created(data, failed)));
        _pending = SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, 4);
        _created.Set(_pending, null);
        _pendingKind = 513; _deadline = DateTime.UtcNow.AddSeconds(20);
        _events.Enqueue("Создание игры через Steam…");
    }

    internal void Join(ulong code)
    {
        EnsureSteam(); _host = false;
        _entered = CallResult<LobbyEnter_t>.Create((CallResult<LobbyEnter_t>.APIDispatchDelegate)
            ((LobbyEnter_t data, bool failed) => Entered(data, failed)));
        _pending = SteamMatchmaking.JoinLobby(new CSteamID(code));
        _entered.Set(_pending, null);
        _pendingKind = 504; _deadline = DateTime.UtcNow.AddSeconds(20);
        _events.Enqueue("Подключение к игре через Steam…");
    }

    internal void Tick()
    {
        if (_disposed) return;
        if (_pendingKind != 0)
        {
            if (DateTime.UtcNow > _deadline) throw new TimeoutException("Steam не ответил за 20 секунд.");
            return;
        }
        if (_lobby.m_SteamID == 0) return;
        if (DateTime.UtcNow - _lastPoll > TimeSpan.FromMilliseconds(250))
        {
            _lastPoll = DateTime.UtcNow;
            ulong local = SteamUser.GetSteamID().m_SteamID;
            var live = new HashSet<ulong>();
            int count = SteamMatchmaking.GetNumLobbyMembers(_lobby);
            for (int i = 0; i < Math.Min(4, count); i++)
            {
                ulong id = SteamMatchmaking.GetLobbyMemberByIndex(_lobby, i).m_SteamID;
                if (id != 0 && id != local) live.Add(id);
            }
            if(!_host&&_owner!=0&&!live.Contains(_owner))
            {_events.Enqueue("Хост закрыл игру. Соединение завершено.");_combat?.Remove(0);Dispose();return;}
            if(!_host&&_combat!=null&&_combat.LocalSlot==0&&DateTime.UtcNow>_connectionDeadline)
                throw new TimeoutException("Нет P2P-соединения с хостом. Проверьте одинаковую версию мода или попробуйте локальную сеть.");
            foreach (ulong removed in _members.Where(x => !live.Contains(x)).ToArray())
            {
                SteamNetworking.CloseP2PSessionWithUser(new CSteamID(removed));
                _greeted.Remove(removed); _events.Enqueue("Игрок покинул лобби.");
                _campaignHashes.Remove(removed);
                if(_slots.Remove(removed,out int slot))_combat?.Remove(slot);
                _realtime.Remove(removed);_combatPending.Remove(removed);_pingOutstanding.Remove(removed);_rtt.Remove(removed);_rttSeen.Remove(removed);
            }
            _members.Clear(); foreach (ulong id in live) _members.Add(id);
            foreach (ulong id in _members)
            {
                // Only members of this explicitly joined lobby may establish a session.
                SteamNetworking.AcceptP2PSessionWithUser(new CSteamID(id));
                if (!_host && !_greeted.Contains(id) && SteamMatchmaking.GetLobbyOwner(_lobby).m_SteamID == id)
                    Send(id, new WireMessage { Build = Build, Name = "Игрок", HeroChoice = _combat?.LocalHeroChoice ?? 0 });
            }
        }
        ReceiveRealtime();
        for (int i = 0; i < 64 && SteamNetworking.IsP2PPacketAvailable(out uint size, Channel); i++)
        {
            if (size == 0 || size > Protocol.MaxPacket) throw new InvalidDataException("Недопустимый размер сетевого пакета.");
            var data = new Il2CppStructArray<byte>(size);
            if (!SteamNetworking.ReadP2PPacket(data, size, out uint read, out CSteamID sender, Channel)) break;
            if (!_members.Contains(sender.m_SteamID)||(!_host&&sender.m_SteamID!=_owner)) continue;
            var bytes = data.ToArray(); if (read != bytes.Length) Array.Resize(ref bytes, (int)read);
            try
            {
            var message = Protocol.Decode(bytes);
            if (message.Build != Build) { Send(sender.m_SteamID, new WireMessage { Kind = "reject", Build = Build, Text = "Несовместимая версия мода." }); continue; }
            if (_host && message.Kind == "hello")
            {
                if(!_slots.TryGetValue(sender.m_SteamID,out int slot))
                {slot=1;while(_slots.ContainsValue(slot))slot++;if(slot>3)continue;_slots[sender.m_SteamID]=slot;_combat?.Register(slot,message.HeroChoice,sender.m_SteamID.ToString());}
                Send(sender.m_SteamID, new WireMessage { Kind = "welcome", Build = Build, Slot = slot,
                    Text = "Соединение с хостом установлено. Ожидание забега хоста." });
                if (_greeted.Add(sender.m_SteamID)) _events.Enqueue("Игрок подключился через Steam. Участников: " + (1 + _greeted.Count) + "/4.");
            }
            else if (!_host && message.Kind == "welcome")
            {
                if(message.Slot<1||message.Slot>3)throw new InvalidDataException("Invalid assigned player slot");
                if(_combat!=null){_combat.Register(0);_combat.LocalSlot=message.Slot;}
                if (_greeted.Add(sender.m_SteamID)) _events.Enqueue(message.Text);
            }
            else if(message.Kind=="combat")
            {
                if(_host && _slots.TryGetValue(sender.m_SteamID,out int slot))_combat?.Accept(slot,message);
                else if(!_host && sender.m_SteamID==SteamMatchmaking.GetLobbyOwner(_lobby).m_SteamID)_combat?.Accept(0,message);
            }
            else if(!_host && message.Kind=="campaign" && sender.m_SteamID==SteamMatchmaking.GetLobbyOwner(_lobby).m_SteamID)
                _campaign?.Accept(message);
            else if (message.Kind == "reject") _events.Enqueue(message.Text);
            }
            catch(Exception e) when(e is InvalidDataException||e is EndOfStreamException||e is System.Text.Json.JsonException)
            {ReportBadPacket(e);}
        }
        if(_host && _campaign!=null && DateTime.UtcNow-_lastCampaignPoll>TimeSpan.FromSeconds(1))
        {
            _lastCampaignPoll=DateTime.UtcNow;
            foreach(ulong peer in _greeted)
            {
                string hash=_campaignHashes.TryGetValue(peer,out var previous)?previous:"";
                try{foreach(var packet in _campaign.Capture(ref hash))_outgoing.Enqueue((peer,packet));_campaignHashes[peer]=hash;}
                catch(IOException){/* Retry after a host save commit finishes. */}
            }
        }
        if(_combat!=null)
        {
            if(_host){foreach(var peer in _slots)PumpCombat(peer.Key,peer.Value);}
            else if(_combat.LocalSlot>0)PumpCombat(_owner,0);
        }
        int attempts=Math.Min(8,_outgoing.Count);
        for(int i=0;i<attempts;i++)
        {
            var packet=_outgoing.Dequeue();if(!_members.Contains(packet.Peer))continue;
            if((SteamNetworking.GetP2PSessionState(new CSteamID(packet.Peer),out var queue)&&queue.m_nBytesQueuedForSend>48*1024)||!Send(packet.Peer,packet.Message))
            {
                // Do not reorder the remaining chunks of this campaign.
                var rest=_outgoing.ToArray();_outgoing.Clear();_outgoing.Enqueue(packet);
                foreach(var item in rest)_outgoing.Enqueue(item);
                break;
            }
        }
        AuditNetwork();
    }

    private void PumpCombat(ulong peer,int slot)
    {
        var realtime=_combat!.TakeRealtime(slot);
        if(DateTime.UtcNow>=_nextPing&&(!_pingOutstanding.TryGetValue(peer,out long pendingPing)||
            (System.Diagnostics.Stopwatch.GetTimestamp()-pendingPing)/(double)System.Diagnostics.Stopwatch.Frequency>=10))
        {
            long stamp=System.Diagnostics.Stopwatch.GetTimestamp();_pingOutstanding[peer]=stamp;
            var ping=new byte[9];ping[0]=12;Buffer.BlockCopy(BitConverter.GetBytes(stamp),0,ping,1,8);SendRealtime(peer,ping);
        }
        bool congested=SteamNetworking.GetP2PSessionState(new CSteamID(peer),out var state)&&state.m_nBytesQueuedForSend>48*1024;
        if(!congested)SendReliableCombat(peer,slot);
        foreach(var bytes in realtime){
            // A newer world frame replaces this one. Keep upstream controls and
            // allow Steam to drain queued menus, report frames and run-end events.
            if(bytes[0]!=3||!congested)SendRealtime(peer,bytes);
        }
    }
    private void SendReliableCombat(ulong peer,int slot)
    {
        if(!_combatPending.TryGetValue(peer,out var pending))_combatPending[peer]=pending=new Queue<WireMessage>();
        if(pending.Count==0)foreach(var message in _combat.Drain(slot,4))pending.Enqueue(message);
        while(pending.Count>0)
        {
            var bytes=Protocol.Encode(pending.Peek());
            if(!SteamNetworking.SendP2PPacket(new CSteamID(peer),bytes,(uint)bytes.Length,EP2PSend.k_EP2PSendReliable,Channel))break;
            pending.Dequeue();
        }
    }
    private void SendRealtime(ulong peer,byte[] bytes)
    {
        _sentRealtimeRaw+=bytes.Length;
        foreach(var datagram in RealtimeWire.Encode(++_sequence,bytes))
        {
            _sentRealtimeBytes+=datagram.Length;
            SteamNetworking.SendP2PPacket(new CSteamID(peer),datagram,(uint)datagram.Length,EP2PSend.k_EP2PSendUnreliableNoDelay,RealtimeChannel);
        }
    }
    private void ReceiveRealtime()
    {
        for(int i=0;i<512&&SteamNetworking.IsP2PPacketAvailable(out uint size,RealtimeChannel);i++)
        {
            if(size==0||size>1200)throw new InvalidDataException("Invalid realtime packet size");
            var data=new Il2CppStructArray<byte>(size);
            if(!SteamNetworking.ReadP2PPacket(data,size,out uint read,out CSteamID sender,RealtimeChannel))break;
            ulong peer=sender.m_SteamID;
            if(!_members.Contains(peer)||(_host?!_slots.ContainsKey(peer):peer!=_owner||_combat==null||_combat.LocalSlot==0))continue;
            var bytes=data.ToArray();if(read!=bytes.Length)Array.Resize(ref bytes,(int)read);
            try
            {
            if(!_realtime.TryGetValue(peer,out var receiver))_realtime[peer]=receiver=new RealtimeWire.Receiver();
            var payload=receiver.Accept(bytes);if(payload==null)continue;
            if(payload[0]==12)
            {
                if(payload.Length!=9)throw new InvalidDataException("Invalid ping");
                payload[0]=13;SendRealtime(peer,payload);continue;
            }
            if(payload[0]==13)
            {
                if(payload.Length!=9)throw new InvalidDataException("Invalid pong");
                long stamp=BitConverter.ToInt64(payload,1);
                if(_pingOutstanding.TryGetValue(peer,out long expected)&&stamp==expected)
                {
                    _rtt[peer]=1000d*(System.Diagnostics.Stopwatch.GetTimestamp()-stamp)/System.Diagnostics.Stopwatch.Frequency;
                    _pingOutstanding.Remove(peer);
                    _rttSeen[peer]=DateTime.UtcNow;
                }
                continue;
            }
            if(_combat!=null&&(_host?(payload[0]==1||payload[0]==9):payload[0]==3))
                _combat.OfferRealtime(_host?_slots[peer]:0,payload);
            }
            catch(Exception e) when(e is InvalidDataException||e is EndOfStreamException)
            {ReportBadPacket(e);}
        }
    }
    private void AuditNetwork()
    {
        if(DateTime.UtcNow>=_nextPing)_nextPing=DateTime.UtcNow.AddSeconds(2);
        if(DateTime.UtcNow<_nextNetworkAudit)return;_nextNetworkAudit=DateTime.UtcNow.AddSeconds(2);
        var report=new System.Text.StringBuilder();report.AppendLine("Steam realtime snapshots use independent unordered datagrams; RTT is round-trip, not visual delay.");
        foreach(var peer in _members)
            if(SteamNetworking.GetP2PSessionState(new CSteamID(peer),out var state))
                report.AppendLine("slot="+(_host?(_slots.TryGetValue(peer,out int slot)?slot:-1):0)+" rttMs="+(_rtt.TryGetValue(peer,out double rtt)&&_rttSeen.TryGetValue(peer,out var seen)&&DateTime.UtcNow-seen<TimeSpan.FromSeconds(10)?rtt.ToString("F0"):"pending-or-stale")+" relay="+state.m_bUsingRelay+" queuedBytes="+state.m_nBytesQueuedForSend+" queuedPackets="+state.m_nPacketsQueuedForSend);
        report.AppendLine("realtimeRawBytes="+_sentRealtimeRaw+" realtimeWireBytes="+_sentRealtimeBytes);
        Diagnostics.Write("network-performance.txt",report.ToString());
    }
    private void ReportBadPacket(Exception error)
    {
        if(DateTime.UtcNow<_nextPacketWarning)return;_nextPacketWarning=DateTime.UtcNow.AddSeconds(5);
        Plugin.Logger.LogWarning("Ignored malformed Steam packet: "+error.GetType().Name);
    }

    private void Created(LobbyCreated_t data, bool failed)
    {
        try
        {
            _pendingKind = 0;
            if (failed || data.m_eResult != EResult.k_EResultOK)
            { _events.Enqueue("Steam не создал лобби: " + data.m_eResult); return; }
            _lobby = new CSteamID(data.m_ulSteamIDLobby);
            if (_disposed) { SteamMatchmaking.LeaveLobby(_lobby); return; }
            SteamMatchmaking.SetLobbyData(_lobby, "whcoop", Build);
            SteamMatchmaking.SetLobbyData(_lobby, "host", SteamUser.GetSteamID().m_SteamID.ToString());
            _events.Enqueue("Игра создана. Код: " + Code + "\nОжидание игроков: 1/4.");
        }
        catch (Exception e) { _events.Enqueue("Ошибка Steam: " + e.Message); }
        finally { _created?.Dispose(); _created = null; }
    }

    private void Entered(LobbyEnter_t data, bool failed)
    {
        try
        {
            _pendingKind = 0;
            if (failed || data.m_EChatRoomEnterResponse != 1)
            { _events.Enqueue("Steam не разрешил вход: " + data.m_EChatRoomEnterResponse); return; }
            _lobby = new CSteamID(data.m_ulSteamIDLobby);
            if (_disposed) { SteamMatchmaking.LeaveLobby(_lobby); return; }
            if (SteamMatchmaking.GetLobbyData(_lobby, "whcoop") != Build)
            { SteamMatchmaking.LeaveLobby(_lobby); _lobby = new CSteamID(0); _events.Enqueue("У хоста другая версия мода."); return; }
            _owner=SteamMatchmaking.GetLobbyOwner(_lobby).m_SteamID;_connectionDeadline=DateTime.UtcNow.AddSeconds(25);
            _events.Enqueue("Лобби найдено. Устанавливается соединение с хостом…");
        }
        catch (Exception e) { _events.Enqueue("Ошибка Steam: " + e.Message); }
        finally { _entered?.Dispose(); _entered = null; }
    }

    private static bool Send(ulong peer, WireMessage message)
    {
        byte[] bytes = Protocol.Encode(message);
        return SteamNetworking.SendP2PPacket(new CSteamID(peer), bytes, (uint)bytes.Length, EP2PSend.k_EP2PSendReliable, Channel);
    }

    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        if(_combat!=null)foreach(int peer in _combat.Peers)_combat.Remove(peer);
        try
        {
            foreach (ulong id in _members) SteamNetworking.CloseP2PSessionWithUser(new CSteamID(id));
            if (_lobby.m_SteamID != 0) SteamMatchmaking.LeaveLobby(_lobby);
        }
        catch (Exception e) { Plugin.Logger.LogWarning(e.Message); }
    }
}


