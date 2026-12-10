using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace WarhammerCoop;

internal sealed class LanLobby : IDisposable
{
    private readonly ConcurrentQueue<string> _events;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<TcpClient> _clients = new();
    private readonly Dictionary<TcpClient, int> _slots = new();
    private TcpListener? _listener;
    private const string Build = Protocol.Build;
    private readonly CampaignTransfer? _campaign;
    private readonly CombatChannel? _combat;
    private int _guests;
    internal int BoundPort => (_listener?.LocalEndpoint as IPEndPoint)?.Port ?? 0;

    internal LanLobby(ConcurrentQueue<string> events,CampaignTransfer? campaign=null,CombatChannel? combat=null) { _events = events;_campaign=campaign;_combat=combat; }

    internal void Host(int port)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start(3);
        _events.Enqueue($"Игра создана. Порт {port}. Ожидание игроков: 1/4.");
        _ = Task.Run(AcceptLoop);
    }

    internal void Join(string address, int port)
    {
        _events.Enqueue("Подключение к хосту…");
        _ = Task.Run(()=>JoinAsync(address, port));
    }

    private async Task AcceptLoop()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var client = await _listener!.AcceptTcpClientAsync(_stop.Token);
                int slot = 1;
                lock (_clients)
                {
                    while (slot <= 3 && _slots.ContainsValue(slot)) slot++;
                    if (slot <= 3) { _clients.Add(client); _slots[client] = slot; _guests = _slots.Count; }
                }
                if (slot > 3) { client.Dispose(); continue; }
                _ = ServeGuest(client, slot);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (!_stop.IsCancellationRequested) _events.Enqueue("Сервер остановлен: " + e.Message); }
    }

    private async Task ServeGuest(TcpClient client, int slot)
    {
        bool accepted = false;
        using var session=CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        Task? publishing=null;
        try
        {
            client.NoDelay = true;
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            handshake.CancelAfter(TimeSpan.FromSeconds(10));
            var stream = client.GetStream();
            var hello = Protocol.Decode(await Protocol.ReadFrame(stream, handshake.Token));
            if (hello.Kind != "hello" || hello.Build != Build) throw new InvalidDataException("Несовместимая версия мода");
            await Protocol.WriteFrame(stream, Protocol.Encode(new WireMessage {
                Kind = "welcome", Build = Build, Slot = slot,
                Text = "Подключение установлено. Ожидание забега хоста."
            }), _stop.Token);
            accepted = true;
            _combat?.Register(slot,hello.HeroChoice,Guid.TryParseExact(hello.Name,"N",out var identity)?identity.ToString("N"):string.Empty);
            publishing=PublishHost(stream,slot,session.Token);
            _events.Enqueue($"Игрок подключился. Участников: {1 + _guests}/4.");
            while (!_stop.IsCancellationRequested)
            {
                var m = Protocol.Decode(await Protocol.ReadFrame(stream, _stop.Token));
                if (m.Kind == "bye") break;
                if(m.Kind=="combat"){_combat?.Accept(slot,m);continue;}
                if (m.Kind != "status") throw new InvalidDataException("Unexpected message");
            }
        }
        catch (OperationCanceledException) { }
        catch (EndOfStreamException) { }
        catch (Exception e) { if (!_stop.IsCancellationRequested) _events.Enqueue("Подключение закрыто: " + e.Message); }
        finally
        {
            session.Cancel();
            if(publishing!=null){try{await publishing;}catch(OperationCanceledException){}catch(Exception e){if(!_stop.IsCancellationRequested)_events.Enqueue(e.Message);}}
            client.Dispose();
            // Retire combat before publishing the slot as free. Otherwise old
            // teardown can erase a newly accepted connection in that slot.
            lock (_clients)
            {
                _combat?.Remove(slot);
                _clients.Remove(client); _slots.Remove(client); _guests = _slots.Count;
            }
            if (accepted && !_stop.IsCancellationRequested) _events.Enqueue($"Игрок отключился. Участников: {1 + _guests}/4.");
        }
    }

    private async Task JoinAsync(string address, int port)
    {
        var client = new TcpClient();
        lock (_clients) _clients.Add(client);
        try
        {
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            handshake.CancelAfter(TimeSpan.FromSeconds(10));
            await client.ConnectAsync(address, port, handshake.Token);
            client.NoDelay = true;
            var stream = client.GetStream();
            await Protocol.WriteFrame(stream, Protocol.Encode(new WireMessage { Build = Build, Name = _combat?.LocalIdentity ?? "", HeroChoice = _combat?.LocalHeroChoice ?? 0 }), handshake.Token);
            var welcome = Protocol.Decode(await Protocol.ReadFrame(stream, handshake.Token));
            if (welcome.Kind != "welcome" || welcome.Build != Build) throw new InvalidDataException("Несовместимая версия мода");
            _events.Enqueue(welcome.Text);
            if(_combat!=null){_combat.Register(0);_combat.LocalSlot=welcome.Slot;}
            using var session=CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            var receiving=ReceiveCampaign(stream,session.Token);
            var heartbeat=SendClient(stream,session.Token);
            await Task.WhenAny(receiving,heartbeat);session.Cancel();
            try{await Task.WhenAll(receiving,heartbeat);}catch(OperationCanceledException){}
        }
        catch (OperationCanceledException) { if (!_stop.IsCancellationRequested) _events.Enqueue("Хост не ответил за 10 секунд."); }
        catch (EndOfStreamException) { if(!_stop.IsCancellationRequested)_events.Enqueue("Хост отключился."); }
        catch (Exception e) { if (!_stop.IsCancellationRequested) _events.Enqueue("Не удалось подключиться: " + e.Message); }
        finally { _combat?.Remove(0);client.Dispose(); lock (_clients) _clients.Remove(client); }
    }

    private async Task PublishHost(Stream stream,int slot,CancellationToken token)
    {
        string hash="";
        DateTime campaignPoll=DateTime.MinValue;
        while(!token.IsCancellationRequested)
        {
            try{
                if(_campaign!=null && DateTime.UtcNow-campaignPoll>TimeSpan.FromSeconds(1))
                {campaignPoll=DateTime.UtcNow;foreach(var packet in _campaign.Capture(ref hash))await Protocol.WriteFrame(stream,Protocol.Encode(packet),token);}
                if(_combat!=null)foreach(var packet in _combat.Drain(slot))await Protocol.WriteFrame(stream,Protocol.Encode(packet),token);
            }
            catch(IOException){if(token.IsCancellationRequested)return;}
            await Task.Delay(_combat==null?15:8,token);
        }
    }
    private async Task ReceiveCampaign(Stream stream,CancellationToken token)
    {
        while(!token.IsCancellationRequested)
        {
            var m=Protocol.Decode(await Protocol.ReadFrame(stream,token));
            if(m.Kind=="campaign")_campaign?.Accept(m);
            else if(m.Kind=="combat")_combat?.Accept(0,m);
            else if(m.Kind=="bye")return;
            else if(m.Kind!="status")throw new InvalidDataException("Unexpected host message");
        }
    }
    private async Task SendClient(Stream stream,CancellationToken token)
    {
        DateTime heartbeat=DateTime.MinValue;
        while(!token.IsCancellationRequested){
            if(_combat!=null)foreach(var packet in _combat.Drain(0))await Protocol.WriteFrame(stream,Protocol.Encode(packet),token);
            if(DateTime.UtcNow-heartbeat>TimeSpan.FromSeconds(3)){heartbeat=DateTime.UtcNow;await Protocol.WriteFrame(stream,Protocol.Encode(new WireMessage{Kind="status"}),token);}
            await Task.Delay(_combat==null?15:8,token);
        }
    }

    public void Dispose()
    {
        _stop.Cancel(); _listener?.Stop();
        lock (_clients) { foreach (var c in _clients) c.Dispose(); _clients.Clear(); }
    }
}
