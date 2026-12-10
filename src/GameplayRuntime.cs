extern alias Game;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Tilemaps;
using UnityEngine.Rendering;
using NativeArrays=Il2CppInterop.Runtime.InteropTypes.Arrays;
using GM=Game::VampireSurvivors.Framework.GameManager;
using Hero=Game::VampireSurvivors.Objects.Characters.CharacterController;
using Multiplayer=Game::VampireSurvivors.Framework.MultiplayerManager;
using AI=Game::VampireSurvivors.Objects.Algorithm.AIType;
using StateMachine=Game::VampireSurvivors.GameStateMachine;
using Object=UnityEngine.Object;
using Tileset=Game::VampireSurvivors.Objects.TilingTileset;
using CursorManager=Game::VampireSurvivors.Framework.Cursors.CursorsManager;
using CursorIndicator=Game::VampireSurvivors.Framework.Cursors.CursorIndicator;
using Stage=Game::VampireSurvivors.Objects.Stage;
using Status=Game::Wilson.Objects.StatusEffects;
using Pickup=Game::VampireSurvivors.Objects.Pickups.Pickup;
using Onslaught=global::VampireSurvivors.Objects.Items.OnslaughtPickup;
using Enemy=Game::VampireSurvivors.Objects.Characters.EnemyController;
using Extremis=Game::Wilson.Objects.Enemies.EnemyInvulnerableExtremisBoss;
using Prop=Game::VampireSurvivors.Objects.Destructible;

namespace WarhammerCoop;

public sealed partial class GameplayRuntime:MonoBehaviour
{
    internal static GameplayRuntime? Instance;
    private CombatChannel? _channel;
    private GM? _game;
    private Hero? _hostHero;
    private StateMachine? _stateMachine;
    private long _scene,_tick,_endedScene;
    private readonly Dictionary<long,Vector3> _displayOrigins=new();
    private Vector3 _cameraStep,_cameraVelocity;
    private float _visualInterval=.05f,_nextChoiceScan;
    private readonly Dictionary<long,Vector3> _enemySteps=new();
    private float _nextFrame,_nextInput,_nextSearch;
    private readonly Dictionary<int,Hero> _heroes=new();
    private readonly Dictionary<IntPtr,(Vector2 Direction,float Time)> _inputs=new();
    private readonly Dictionary<int,int> _assetIds=new();
    private readonly Dictionary<int,byte[]> _assetPackets=new();
    private readonly HashSet<int> _pixelRequests=new();
    private readonly Queue<Sprite> _assetWork=new();
    private readonly Dictionary<int,HashSet<int>> _sentAssets=new();
    private readonly Dictionary<int,HashSet<long>> _pendingMapChanges=new();
    private readonly HashSet<long> _retiredTiles=new();
    private readonly List<long> _queuedTiles=new();
    private readonly Dictionary<long,RenderState> _tiles=new();
    private readonly Dictionary<(int Map,int X,int Y,int WrapX,int WrapY),long> _tileKeys=new();
    private readonly HashSet<(int Map,int X,int Y,int WrapX,int WrapY)> _scannedTileKeys=new();
    private float _nextMapScan;
    private readonly List<MapRegion> _mapRegions=new();
    private sealed class MapRegion
    {
        internal Tilemap Map=null!;
        internal BoundsInt Bounds;
        internal int Layer,Order,Id;
        internal Vector3 Scale,Origin;
        internal Color Color;
        internal Vector3 Offset;
        internal int WrapX,WrapY;
        internal float Priority;
    }
    private int _tilemapIndex,_tileX,_tileY;
    private long _tileId=-4294967296L;
    private bool _mapDone,_mapScripted;
    private readonly Dictionary<int,Sprite> _remoteAssets=new();
    private readonly Dictionary<long,SpriteRenderer> _remoteObjects=new();
    private readonly Dictionary<long,RenderState> _pendingTiles=new();
    private readonly Dictionary<int,List<RenderState>> _waitingSprites=new();
    private void ApplyPendingAsset(int asset)
    {
        if(_waitingSprites.Remove(asset,out var sprites))foreach(var state in sprites)Apply(state,false);
        foreach(var tile in _pendingTiles.Values.Where(t=>t.Asset==asset).ToArray()){_pendingTiles.Remove(tile.Id);Apply(tile,true);}
    }
    private readonly HashSet<long> _staticIds=new();
    private readonly Dictionary<long,RenderState> _targets=new();
    private Camera? _camera;
    private Material? _material;
    private CombatFrame? _frame;
    private bool _viewActive;
    private readonly List<Canvas> _hiddenCanvases=new();
    private readonly List<Camera> _hiddenCameras=new();
    private string _status="Waiting for the host to start a run";
    private readonly CombatChoices _choices=new();
    private readonly OrkRaid _orks=new();
    private float _nextAudit;
    private bool _runActive;
    private int _runPartySize;
    private readonly Dictionary<int,long> _peerGenerations=new();
    private readonly Dictionary<int,float> _spawnRetry=new();
    private readonly NativeHud _hud=new();
    private readonly RevivalOverlay _revivalOverlay=new();
    private readonly Dictionary<int,DownedHero> _downed=new();
    private readonly HashSet<IntPtr> _downedRenderers=new();
    private readonly Dictionary<IntPtr,(Game::VampireSurvivors.Graphics.SpriteTrail Trail,bool Enabled)> _coopTrails=new();
    private readonly Dictionary<IntPtr,(SpriteRenderer Renderer,bool ForcedOff)> _trailGhosts=new();
    private sealed class DownedHero
    {
        internal Hero Hero=null!;
        internal SpriteRenderer Body=null!;
        internal bool RendererEnabled,AnimationEnabled,TrailEnabled;
        internal List<(SpriteRenderer Renderer,bool Enabled,bool ForcedOff)> Renderers=new();
    }
    private readonly Dictionary<int,(bool Held,float Time)> _reviveHeld=new();
    private readonly Dictionary<int,float> _reviveProgress=new();
    private float _nextHud;
    private float _nextHudError;
    private float _lastWorldAt,_nextPacketError;
    private readonly System.Diagnostics.Stopwatch _performance=System.Diagnostics.Stopwatch.StartNew();
    private long _performanceAt,_updateTicks,_sampleWorldTick;
    private long _hudTicks,_mapTicks,_worldTicks;
    private int _worldSprites;
    private int _worldSentSprites,_worldRawBytes;
    private int _updateCount,_receivedFrames;
    private bool _backgroundWasEnabled;

    public GameplayRuntime(IntPtr p):base(p){}
    public void Awake()
    {
        Instance=this;
        InstallBattleFeedback();
        var effects=new Harmony("local.warhammercoop.effectactivation");
        var refresh=new HarmonyMethod(typeof(GameplayRuntime),nameof(RefreshWeaponEmitters));
        effects.Patch(AccessTools.DeclaredMethod(typeof(Game::VampireSurvivors.Objects.Weapons.Weapon),"InitWeapon"),postfix:refresh);
        effects.Patch(AccessTools.DeclaredMethod(typeof(global::Wilson.FlamerProjectile),"InitProjectile"),postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(TrackFlamerProjectile)));
        effects.Patch(AccessTools.DeclaredMethod(typeof(Prop),"Awake"),postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(TrackCoverProp)));
        effects.Patch(AccessTools.DeclaredMethod(typeof(Tileset),"Construct"),postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(TrackCoverSet)));
        effects.Patch(AccessTools.DeclaredMethod(typeof(CursorManager),"Awake"),postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(TrackCursorManager)));
        var wrath=typeof(global::Wilson.Objects.Weapons.EmperorsWrathWeapon);
        effects.Patch(AccessTools.DeclaredMethod(wrath,"OnStart"),postfix:refresh);
        effects.Patch(AccessTools.DeclaredMethod(wrath,"SetVisible"),postfix:refresh);
        InstallResumeSafety();
        var director=new Harmony("local.warhammercoop.spawncentres");
        foreach(var boss in new[]{typeof(Extremis),typeof(Game::Wilson.Objects.Enemies.EnemyMortarion),typeof(Game::Wilson.Objects.Enemies.EnemySkarbrand),typeof(Game::Wilson.Objects.Enemies.EnemyNagash)})
            director.Patch(AccessTools.DeclaredMethod(boss,"StartIntroSequence"),prefix:new HarmonyMethod(typeof(GameplayRuntime),nameof(WatchBossIntro)));
        director.Patch(AccessTools.Method(typeof(Game::Wilson.Objects.WarningZone),"PlayWarning"),postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(TrackGroundWarning)));
        director.Patch(AccessTools.Method(typeof(GM),"ConvertStageRescueFollower"),postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(ArmRescuedAlly)));
        director.Patch(AccessTools.Method(typeof(Game::Wilson.Objects.Enemies.EnemyInvulnerableExtremisBoss),"PlayDeathSequence"),prefix:new HarmonyMethod(typeof(GameplayRuntime),nameof(WatchBossEnding)));
        director.Patch(AccessTools.Method(typeof(GM),"SummonStageEndEvent"),prefix:new HarmonyMethod(typeof(GameplayRuntime),nameof(BeginBossEnding)));
        director.Patch(AccessTools.Method(typeof(Game::Wilson.Objects.Pickups.Frenzon),"GetTaken"),prefix:new HarmonyMethod(typeof(GameplayRuntime),nameof(BeforeFrenzon)),postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(ShareFrenzon)));
        director.Patch(AccessTools.Method(typeof(Pickup),"GoToLowestHealthPlayer"),postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(CheckHealingTarget)));
        director.Patch(AccessTools.Method(typeof(Onslaught),"StopTimeAndIncreaseSpeed"),postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(ShareOnslaught)));
        director.Patch(AccessTools.Method(typeof(Onslaught),"ResumeTimeAndSpeed"),postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(EndOnslaught)));
        director.Patch(AccessTools.Method(typeof(GM),"ApplyPurchasedPowerUpData"),postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(RecordPurchased)));
        foreach(string method in new[]{"SpawnOneUnitInOuterRect","SpawnEnemiesTiled","SpawnEnemiesMapped"})
            director.Patch(AccessTools.Method(typeof(Stage),method),
            prefix:new HarmonyMethod(typeof(GameplayRuntime),nameof(EnterRegularSpawn)),
            finalizer:new HarmonyMethod(typeof(GameplayRuntime),nameof(LeaveRegularSpawn)));
        director.Patch(typeof(Stage).GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.DeclaredOnly).Single(m=>m.Name=="SpawnEnemy"&&!m.IsGenericMethod&&m.ReturnType==typeof(GameObject)),
            prefix:new HarmonyMethod(typeof(GameplayRuntime),nameof(DistributeRegularSpawn)),
            postfix:new HarmonyMethod(typeof(GameplayRuntime),nameof(TargetSpawnPlayer)));
        director.Patch(AccessTools.Method(typeof(Enemy),"Despawn"),prefix:new HarmonyMethod(typeof(GameplayRuntime),nameof(ReleaseSpawn)));
        new Harmony("local.warhammercoop.enemyvisibility").Patch(AccessTools.Method(typeof(Stage),"ShouldDespawnEnemyOutsideRect"),
            prefix:new HarmonyMethod(typeof(GameplayRuntime),nameof(KeepEnemyNearGuest)));
        new Harmony("local.warhammercoop.projectilevisibility").Patch(AccessTools.Method(typeof(Game::VampireSurvivors.Objects.Projectiles.Projectile),"CheckIfVisibleOnScreen"),
            prefix:new HarmonyMethod(typeof(GameplayRuntime).GetMethod(nameof(KeepProjectileInGuestView),BindingFlags.Static|BindingFlags.NonPublic)));
        new Harmony("local.warhammercoop.input").Patch(AccessTools.Method(typeof(Hero),"HandlePlayerInput"),
            prefix:new HarmonyMethod(typeof(GameplayRuntime).GetMethod(nameof(RemoteInput),BindingFlags.Static|BindingFlags.NonPublic)));
        new Harmony("local.warhammercoop.screenbounds").Patch(AccessTools.Method(typeof(Hero),"ShouldStopAtScreenEdge"),
            prefix:new HarmonyMethod(typeof(GameplayRuntime).GetMethod(nameof(IndependentScreenMovement),BindingFlags.Static|BindingFlags.NonPublic)));
        new Harmony("local.warhammercoop.downed").Patch(AccessTools.Method(typeof(Hero),"OnDeath"),
            prefix:new HarmonyMethod(typeof(GameplayRuntime).GetMethod(nameof(AllowNativeDeath),BindingFlags.Static|BindingFlags.NonPublic)));
    }
    internal bool InBattleView=>_channel?.IsHost==true?(_runActive&&!_awaitingReport):(_viewActive&&_frame!=null&&!_hud.ShowingResults);
    internal bool RemoteRunActive=>_channel!=null&&!_channel.IsHost&&_viewActive;
    internal void Begin(CombatChannel channel)
    {
        Stop();_backgroundWasEnabled=Application.runInBackground;
        Application.runInBackground=true;_channel=channel;
        if(!channel.IsHost)GuestVisualAssets.Ensure();
        _performanceAt=_performance.ElapsedTicks;_updateTicks=0;_updateCount=0;_receivedFrames=0;_sampleWorldTick=_tick;
        _hudTicks=0;_mapTicks=0;_worldTicks=0;
    }
    internal void Stop()
    {
        ClearDowned();_revivalOverlay.Clear();
        if(_particleMesh!=null)Object.Destroy(_particleMesh);_particleMesh=null;
        ClearBarricades();ClearSpawnVisibility();_coverProps.Clear();_coverSets.Clear();_cursorManagers.Clear();
        RestoreCoopTrails();
        if(_channel!=null)Application.runInBackground=_backgroundWasEnabled;
        foreach(int slot in _heroes.Keys.ToArray())RemoveHero(slot);
        _publishedRoster.Clear();_nextRoster=0;_awaitingReport=false;_showingReport=false;
        _savedKits.Clear();_heroIdentities.Clear();
        _orks.Reset();
        _hud.Clear();_reviveHeld.Clear();_reviveProgress.Clear();
        _channel=null;_game=null;_hostHero=null;_runActive=false;_inputs.Clear();_floorTracks.Clear();_choices.Reset();_sentAssets.Clear();_pendingMapChanges.Clear();_retiredTiles.Clear();_peerGenerations.Clear();RestoreView();
        foreach(var obj in _remoteObjects.Values)if(obj!=null)Object.Destroy(obj.gameObject);
        _remoteObjects.Clear();_targets.Clear();_displayOrigins.Clear();_enemySteps.Clear();_staticIds.Clear();_pendingTiles.Clear();_waitingSprites.Clear();_frame=null;
        foreach(var pair in _remoteAssets)if(pair.Value!=null&&!_borrowedSprites.Contains(pair.Key)){var texture=pair.Value.texture;Object.Destroy(pair.Value);if(texture!=null&&!_borrowedTextures.Contains(pair.Key))Object.Destroy(texture);}
        _spriteLibrary.Clear();_borrowedSprites.Clear();_borrowedTextures.Clear();_hudSources.Clear();_fallbackPackets.Clear();_fallbacks.Clear();_requestedFallbacks.Clear();
        _assetIds.Clear();_pixelRequests.Clear();_assetWork.Clear();_assetPackets.Clear();
        foreach(var sprite in _effectSprites.Values)if(sprite!=null)Object.Destroy(sprite);_effectSprites.Clear();
        foreach(var hitMaterial in _generatedHitMaterials)if(hitMaterial!=null)Object.Destroy(hitMaterial);_generatedHitMaterials.Clear();
        GuestVisualAssets.ClearMaterialIndex();_remoteMaterials.Clear();_remoteRecipes.Clear();_emitterKeys.Clear();_effectRecipes.Clear();_shaderKinds.Clear();_sentEffects.Clear();
        _flameAssets.Clear();_pendingFlameSamplers.Clear();_remoteAssets.Clear();_endedScene=0;_scene=0;
    }
    public void Update()
    {
        if(_channel==null)return;
        long started=_performance.ElapsedTicks;
        try
        {
            if(!_channel.IsHost&&_channel.LocalSlot>0&&_channel.Peers.Length==0){Stop();return;}
            if(!_channel.IsHost&&GuestVisualAssets.Ready)_spriteLibrary.Prepare();
            foreach(var packet in _channel.TakeIncoming())
            {
                try
                {
                if(_channel.IsHost)
                {
                    if(packet.Bytes.Length>0&&packet.Bytes[0]==21){_channel.ReceivePick(packet.Peer,packet.Bytes);continue;}
                    if(packet.Bytes.Length==5&&packet.Bytes[0]==16)
                    {
                        int id=BitConverter.ToInt32(packet.Bytes,1);
                        if(_hudSources.ContainsKey(id)&&_sentAssets.TryGetValue(packet.Peer,out var sent)&&sent.Contains(id)&&_requestedFallbacks.Add((packet.Peer,id)))_fallbacks.Enqueue((packet.Peer,id));
                        continue;
                    }
                    if(packet.Bytes.Length==2&&packet.Bytes[0]==9){_reviveHeld[packet.Peer]=(packet.Bytes[1]==1,Time.unscaledTime);continue;}
                    if(packet.Bytes.Length==14&&packet.Bytes[0]==10&&packet.Bytes[1]==112){if(BitConverter.ToInt64(packet.Bytes,2)==_scene)ActivateGoal(BitConverter.ToInt32(packet.Bytes,10));continue;}
                    if(packet.Bytes.Length==2&&packet.Bytes[0]==10&&packet.Bytes[1]==113){NativeHud.OpenVisibleArmory();continue;}
                    if(packet.Bytes.Length==14&&packet.Bytes[0]==10&&packet.Bytes[1]==114){if(BitConverter.ToInt64(packet.Bytes,2)==_scene)NativeHud.ClickArmory(BitConverter.ToInt32(packet.Bytes,10));continue;}
                    if(packet.Bytes.Length==2&&packet.Bytes[0]==10){RequestPause(packet.Bytes[1]);continue;}
                    if(packet.Bytes.Length>0&&packet.Bytes[0]==6){_choices.AcceptSelection(packet.Peer,packet.Bytes,_channel);continue;}
                    if(packet.Bytes.Length>0&&packet.Bytes[0]==14){_choices.AcceptSuggestion(packet.Peer,packet.Bytes,_channel);continue;}
                    var input=CombatWire.ReadInput(packet.Bytes);
                    if(_heroes.TryGetValue(packet.Peer,out var hero)&&hero!=null)_inputs[hero.Pointer]=(new Vector2(input.X,input.Y),Time.unscaledTime);
                }
                else Receive(packet.Bytes);
                }
                catch(Exception e) when(e is InvalidDataException||e is EndOfStreamException)
                {
                    if(Time.unscaledTime>=_nextPacketError){_nextPacketError=Time.unscaledTime+5;Plugin.Logger.LogWarning("Ignored invalid combat packet: "+e.GetType().Name);}
                }
            }
            if(_channel.IsHost){PublishRoster();}
            else if(_channel.LocalSlot>0 && Time.unscaledTime>=_nextInput)
            {
                _nextInput=Time.unscaledTime+.03f;
                float x=(Input.GetKey(KeyCode.D)||Input.GetKey(KeyCode.RightArrow)?1:0)-(Input.GetKey(KeyCode.A)||Input.GetKey(KeyCode.LeftArrow)?1:0);
                float y=(Input.GetKey(KeyCode.W)||Input.GetKey(KeyCode.UpArrow)?1:0)-(Input.GetKey(KeyCode.S)||Input.GetKey(KeyCode.DownArrow)?1:0);
                var direction=Vector2.ClampMagnitude(new Vector2(x,y),1);
                if(!Application.isFocused)direction=Vector2.zero;
                _channel.Send(0,CombatWire.Input(direction.x,direction.y),true);
                _channel.Send(0,new byte[]{9,(byte)(Application.isFocused&&Input.GetKey(KeyCode.E)?1:0)},true);
            }
            if(!_channel.IsHost&&_viewActive&&_frame!=null)
            {
                WarmFlames();
                _hud.Tick(_remoteAssets);
                _hud.HandlePointer(HudAction);
                if(_channel==null||!_viewActive)return;
                if(_hud.ShowingPause&&Application.isFocused){
                    if(Input.GetKeyDown(KeyCode.Q))HudAction(108,0);
                    else if(Input.GetKeyDown(KeyCode.E))HudAction(107,0);
                    else if(Input.GetKeyDown(KeyCode.X))HudAction(98,0);
                    else if(Input.GetKeyDown(KeyCode.Z))HudAction(97,0);
                    else if(Input.GetKeyDown(KeyCode.LeftControl)||Input.GetKeyDown(KeyCode.RightControl))HudAction(110,0);
                    else if(Input.GetKeyDown(KeyCode.LeftShift)||Input.GetKeyDown(KeyCode.RightShift))HudAction(104,0);
                    else if(Input.GetKeyDown(KeyCode.Tab)){HudAction(109,0);return;}
                    else if(Input.GetKeyDown(KeyCode.Escape))HudAction(111,0);
                    return;
                }
                _choices.GuestInput(_channel);
                if(!_viewActive||_frame==null)return;
                if(Application.isFocused&&_hud.ShowingResults&&(Input.GetKeyDown(KeyCode.Escape)||Input.GetKeyDown(KeyCode.Return))){HudAction(101,0);return;}
                if(Application.isFocused&&Input.GetKeyDown(KeyCode.Escape))_channel.Send(0,new byte[]{10,0});
                _revivalOverlay.Update(_frame.Players,_channel.LocalSlot,_camera);
            }
        }
        catch(Exception e){Plugin.Logger.LogError("Combat: "+e);_status=e.Message;}
        finally
        {
            _updateTicks+=_performance.ElapsedTicks-started;_updateCount++;
            double seconds=(_performance.ElapsedTicks-_performanceAt)/(double)System.Diagnostics.Stopwatch.Frequency;
            if(seconds>=5&&_channel!=null)
            {
                double updateMs=1000d*_updateTicks/System.Diagnostics.Stopwatch.Frequency/Math.Max(1,_updateCount);
                double worldHz=(_channel.IsHost?_tick-_sampleWorldTick:_receivedFrames)/seconds;
                Diagnostics.Write("performance.txt",
                    $"role={(_channel.IsHost?"host":"guest")} fps={_updateCount/seconds:F1} worldHz={worldHz:F1} modUpdateMs={updateMs:F2} hudMs={1000d*_hudTicks/System.Diagnostics.Stopwatch.Frequency/_updateCount:F2} mapMs={1000d*_mapTicks/System.Diagnostics.Stopwatch.Frequency/_updateCount:F2} worldMs={1000d*_worldTicks/System.Diagnostics.Stopwatch.Frequency/_updateCount:F2} incoming={_channel.IncomingCount} worldAgeMs={(_frame!=null?1000*(Time.unscaledTime-_lastWorldAt):-1):F0} timeScale={Time.timeScale:F2} background={Application.runInBackground} objects={_remoteObjects.Count} dynamic={(_channel.IsHost?_worldSprites:_targets.Count)} sentSpritesMax={_worldSentSprites} rawFrameBytesMax={_worldRawBytes}\n");
                _performanceAt=_performance.ElapsedTicks;_updateTicks=0;_updateCount=0;_receivedFrames=0;_sampleWorldTick=_tick;
                _hudTicks=0;_mapTicks=0;_worldTicks=0;
            }
        }
    }
    public void LateUpdate()
    {
        if(_channel==null)return;
        if(_channel.IsHost)
        {
            if(_runActive&&_hostHero!=null)
                foreach(var hero in _heroes.Values.Append(_hostHero))SuppressCoopTrail(hero);
            else RestoreCoopTrails();
            foreach(var downed in _downed.Values)
            {
                // Trail ghosts live under a shared scene container, outside the hero.
                if(downed.Hero!=null&&downed.Hero._spriteTrail!=null){downed.Hero._spriteTrail.setVisible(false);downed.Hero._spriteTrail.enabled=false;}
                foreach(var item in downed.Renderers)if(item.Renderer!=null){item.Renderer.enabled=false;item.Renderer.forceRenderingOff=true;}
            }
            if(_game!=null&&_hostHero!=null&&_heroes.Count>0)
            {
                HideLocalMarker(_hostHero);
                foreach(var hero in _heroes.Values)if(hero!=null)HideLocalMarker(hero);
            }
            if(FreeMovement && _game!=null && _hostHero!=null && _heroes.Count>0 && Camera.main!=null)
            {
                var target=_hostHero;
                if(target._isDead||target.CurrentHp<=0)
                {
                    int lowestSlot=int.MaxValue;
                    foreach(var pair in _heroes)
                        if(pair.Key<lowestSlot&&pair.Value!=null&&!pair.Value._isDead&&pair.Value.CurrentHp>0)
                        {target=pair.Value;lowestSlot=pair.Key;}
                }
                var camera=Camera.main;
                var p=target.transform.position;
                camera.transform.position=new Vector3(p.x,p.y,camera.transform.position.z);
                if(_runActive)foreach(var hero in _heroes.Values.Append(_hostHero))
                    if(hero!=null&&hero.HealthBar!=null&&hero.HealthBar.gameObject.activeInHierarchy)hero.HealthBar.Update();
            }
            try{HostUpdate();}catch(Exception e){Plugin.Logger.LogError("Host combat: "+e);}
        }
        else if(_viewActive && _frame!=null && _camera!=null)
        {
            foreach(var canvas in _hiddenCanvases)if(canvas!=null&&canvas.enabled)canvas.enabled=false;
            float blend=Mathf.Clamp01((Time.unscaledTime-_lastWorldAt)/_visualInterval);
            var localPlayer=_frame.Players.Find(p=>p.Slot==_channel.LocalSlot);
            foreach(var player in _frame.Players)if(player.Slot==_channel.LocalSlot)
                {
                if(_frame.ScriptedCamera){_camera.transform.position=new Vector3(_frame.CameraX,_frame.CameraY,_frame.CameraZ);_cameraVelocity=Vector3.zero;break;}
                var watched=player;
                if(player.Dead){var alive=_frame.Players.FirstOrDefault(p=>!p.Dead&&p.Hp>0);if(alive.Hp>0)watched=alive;}
                var goal=new Vector3(watched.X,watched.Y,_frame.CameraZ);
                if((_camera.transform.position-goal).sqrMagnitude>4){_camera.transform.position=goal;_cameraVelocity=Vector3.zero;}
                else{
                    float ahead=Mathf.Clamp((Time.unscaledTime-_lastWorldAt)/_visualInterval,0,1);
                    _camera.transform.position=Vector3.SmoothDamp(_camera.transform.position,goal+(player.Dead?Vector3.zero:_cameraStep*ahead),ref _cameraVelocity,.045f,Mathf.Infinity,Time.unscaledDeltaTime);
                }
            }
            foreach(var pair in _targets)
                if(_remoteObjects.TryGetValue(pair.Key,out var renderer)&&renderer!=null)
                {
                    var target=new Vector3(pair.Value.X,pair.Value.Y,pair.Value.Z);
                    if(!localPlayer.Dead&&!_frame.ScriptedCamera&&localPlayer.Renderer!=0&&pair.Key==localPlayer.Renderer){
                        var cameraPos=_camera.transform.position;
                        renderer.transform.position=new Vector3(cameraPos.x+target.x-localPlayer.X,cameraPos.y+target.y-localPlayer.Y,target.z);
                    }
                    else if((pair.Value.Flip&4)!=0)
                    {
                        var center=_camera.transform.position;
                        var delta=target-center;
                        float radius=_camera.orthographicSize;
                        var normalized=new Vector2(delta.x/(radius*_camera.aspect),delta.y/radius);
                        bool atEdge=Math.Abs(normalized.x)>=1||Math.Abs(normalized.y)>=1;
                        float margin=Mathf.Clamp(pair.Value.CursorProportion>0?pair.Value.CursorProportion:.45f,.1f,.45f);
                        float factor=1;
                        if(atEdge){
                            float extent=pair.Value.Height;
                            float safeX=Math.Max(.1f,radius*_camera.aspect*.90f-extent);
                            float safeY=Math.Max(.1f,radius*.86f-extent);
                            factor=Math.Max(normalized.magnitude/(2*margin),Math.Max(Math.Abs(delta.x)/safeX,Math.Abs(delta.y)/safeY));
                        }
                        int role=(int)pair.Value.Width;bool outside=atEdge;
                        renderer.enabled=role==0||(role==1?!outside:outside);
                        var position=new Vector3(center.x+delta.x/factor,center.y+delta.y/factor,target.z);
                        if(role==3){
                            var direction=new Vector2(delta.x,delta.y).normalized;
                            renderer.transform.rotation=Quaternion.Euler(0,0,Mathf.Atan2(direction.y,direction.x)*Mathf.Rad2Deg-90);
                            position+=(Vector3)direction*pair.Value.Height;
                        }
                        renderer.transform.position=position;
                    }
                    else if(_displayOrigins.TryGetValue(pair.Key,out var from)){
                        var position=Vector3.Lerp(from,target,blend);
                        if(blend>=1&&_enemySteps.TryGetValue(pair.Key,out var step)&&_frame.Phase.EndsWith("Playing",StringComparison.Ordinal))
                            position+=step*Mathf.Clamp((Time.unscaledTime-_lastWorldAt-_visualInterval)/_visualInterval,0,.75f);
                        renderer.transform.position=position;
                    }
                }
            PollAudio();UpdateImpacts();
            _hud.AnchorWorld(_camera,id=>_remoteObjects.TryGetValue(id,out var renderer)&&renderer!=null?renderer.transform.position:(Vector3?)null);
        }
    }
    private static void HideLocalMarker(Hero hero)
    {if(hero._multiplayerIndicator!=null)hero._multiplayerIndicator.enabled=false;}
    private readonly Dictionary<int,(long Generation,string Roster)> _publishedRoster=new();
    private float _nextRoster;
    private void PublishRoster()
    {
        if(Time.unscaledTime<_nextRoster)return;
        _nextRoster=Time.unscaledTime+.5f;
        var options=Game::VampireSurvivors.AppStateMachine.Instance?.Options;
        if(options==null)return;
        var page=InBattleView?null:Object.FindObjectOfType<Game::Wilson.UI.WSSiloSelectionPage>();
        int silo=page!=null?(int)page.SelectedSiloType:_hostHero!=null?((int)_hostHero.CharacterType>=5100?2:1):0;
        var ids=new SortedSet<int>();
        void Add(Game::VampireSurvivors.Data.PlayerOptionsData? profile)
        {
            if(profile?.UnlockedCharacters==null)return;
            foreach(var hero in profile.UnlockedCharacters)if((int)hero>=5000&&(int)hero<5200&&(silo==0||((int)hero<5100?1:2)==silo))ids.Add((int)hero);
        }
        Add(options.Config);
        if(options.MainGameConfig?.SilosSaveData!=null)foreach(var entry in options.MainGameConfig.SilosSaveData)Add(entry.Value);
        var channel=_channel!;channel.HostRoster=ids.ToArray();string key=string.Join(",",ids);
        foreach(int peer in channel.Peers)
        {
            var stamp=(channel.Generation(peer),key);
            if(_publishedRoster.TryGetValue(peer,out var prev)&&prev==stamp)continue;
            using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
            w.Write((byte)17);w.Write((byte)ids.Count);foreach(int id in ids)w.Write((ushort)id);
            channel.Send(peer,stream.ToArray());_publishedRoster[peer]=stamp;
        }
    }
    private Vector3 GuestViewCentre(int slot){
        if(_heroes.TryGetValue(slot,out var hero)&&hero!=null&&!hero._isDead&&hero.CurrentHp>0)return hero.transform.position;
        if(_hostHero!=null&&!_hostHero._isDead&&_hostHero.CurrentHp>0)return _hostHero.transform.position;
        foreach(var ally in _heroes.OrderBy(p=>p.Key))if(ally.Value!=null&&!ally.Value._isDead&&ally.Value.CurrentHp>0)return ally.Value.transform.position;
        return hero!=null?hero.transform.position:_hostHero!.transform.position;
    }
    private void HostUpdate()
    {
        foreach(int peer in _channel!.Peers)
        {
            long generation=_channel.Generation(peer);
            if(!_peerGenerations.TryGetValue(peer,out long previous)||previous!=generation)
            {
                RemoveHero(peer);_sentEffects.Remove(peer);_sentAssets.Remove(peer);_requestedFallbacks.RemoveWhere(pair=>pair.Peer==peer);_pendingMapChanges.Remove(peer);_choices.Forget(peer);
                _peerGenerations[peer]=generation;
            }
        }
        if(_channel.PickRound>0){_awaitingReport=false;_showingReport=false;return;}
        if(TickBattleReport())return;
        if(Time.unscaledTime>=_nextSearch)
        {
            _nextSearch=Time.unscaledTime+1;
            var current=_game!=null&&_game.gameObject.activeInHierarchy&&_game._mainCharacters!=null&&_game._mainCharacters.Count>0&&_game.PlayerOne!=null?_game:Resources.FindObjectsOfTypeAll<GM>().FirstOrDefault(g=>g!=null&&g.gameObject.activeInHierarchy&&g._mainCharacters!=null&&g._mainCharacters.Count>0&&g.PlayerOne!=null);
            if(current!=null && (_game==null||_game.Pointer!=current.Pointer||_hostHero==null||_hostHero.Pointer!=current.PlayerOne.Pointer))NewScene(current);
            else if(current==null&&_runActive&&!_awaitingReport)
            {
                foreach(int peer in _channel!.Peers)_channel.Send(peer,CombatWire.End(_scene));
                _runActive=false;ClearBarricades();ClearSpawnVisibility();ClearDowned();_revivalOverlay.Clear();
                _heroes.Clear();_inputs.Clear();_floorTracks.Clear();_game=null;_stateMachine=null;_choices.Reset();
            }
        }
        // The game manager survives through results and menus. Once the run
        // ends, do not rebuild revival markers from its retained dead heroes.
        if(!_runActive||_game==null||_hostHero==null)return;
        bool results=_stateMachine!=null&&_stateMachine.CurrentStateName.EndsWith("GameStateGameOver",StringComparison.Ordinal);
        if(results&&!_awaitingReport){_awaitingReport=true;_reportDeadline=Time.unscaledTime+3;}
        if(!results){
        foreach(int peer in _channel!.Peers)
            if(!_heroes.ContainsKey(peer)&&_game.IsGameRunning&&(!_spawnRetry.TryGetValue(peer,out float retry)||Time.unscaledTime>=retry))
            {
                _spawnRetry[peer]=Time.unscaledTime+5;
                try{SpawnRemote(peer);}
                catch(Exception e){RemoveHero(peer);Plugin.Logger.LogError("Remote hero creation: "+e);}
            }
        foreach(int removed in _heroes.Keys.Where(p=>!_channel.Peers.Contains(p)).ToArray())
        {RemoveHero(removed);_pendingMapChanges.Remove(removed);}
        ApplyPartyEquipmentLimits();
        RefreshBarricades();
        BlockCoverCrossings();
        if(_bossEnding)CheckBombardment();else{CheckGuestFloor();TickRevival();}
        RefreshSpawnVisibility();
        if(_stateMachine==null||!_stateMachine.CurrentStateName.EndsWith("Playing",StringComparison.Ordinal)||_choices.Owner>=0||Time.unscaledTime>=_nextChoiceScan)
        {
            _nextChoiceScan=Time.unscaledTime+.2f;
            _choices.TickHost(_game,_channel,_heroes);
        }
        }
        if(Time.unscaledTime>=_nextHud)
        {
            long hudStarted=_performance.ElapsedTicks;
            _nextHud=Time.unscaledTime+.2f;
            foreach(var hero in _heroes)
            {
                try
                {
                byte[]? hud=_hud.Capture(_scene,hero.Key,hero.Value,HudAsset,_choices,_heroes.Values.Append(_hostHero));
                if(hud!=null)
                {
                    if(!_sentAssets.TryGetValue(hero.Key,out var sent))_sentAssets[hero.Key]=sent=new HashSet<int>();
                    foreach(var asset in _assetPackets)if(sent.Add(asset.Key))_channel.Send(hero.Key,asset.Value);
                    _channel.Send(hero.Key,hud,true);
                }
                }
                catch(Exception e)
                {
                    // A broken native widget must not interrupt world replication or ally input.
                    if(Time.unscaledTime>=_nextHudError)
                    {
                        _nextHudError=Time.unscaledTime+5;
                        Plugin.Logger.LogError("Native co-op HUD for slot "+hero.Key+": "+e);
                    }
                }
            }
            _hudTicks+=_performance.ElapsedTicks-hudStarted;
        }
        // Additional ork raids are disabled while co-op gameplay is validated.
        if(Time.unscaledTime>=_nextAudit)
        {
            _nextAudit=Time.unscaledTime+5;
            string audit="tick="+_tick+" host="+_hostHero.transform.position+" hp="+_hostHero.CurrentHp;
            foreach(var pair in _heroes){var h=pair.Value;_inputs.TryGetValue(h.Pointer,out var input);audit+="\nslot="+pair.Key+" pos="+h.transform.position+" input="+input.Direction+" hp="+h.CurrentHp+" weapons="+h.WeaponsManager.ActiveEquipment.Count;}
            Diagnostics.Write("combat-state.txt",audit);
        }
        var peers=_channel.Peers;
        if(peers.Length==0)return;
        SendFallback();
        for(int i=0;i<2&&_assetWork.Count>0;i++)ExportAsset(_assetWork.Dequeue());
        long mapStarted=_performance.ElapsedTicks;
        if(_mapScripted!=ScriptedBattleCamera||(_mapDone&&Time.unscaledTime>=_nextMapScan))StartMapScan();
        ScanMap(2048);
        _mapTicks+=_performance.ElapsedTicks-mapStarted;
        if(Time.unscaledTime<_nextFrame)return;_nextFrame=Math.Max(_nextFrame+1f/40,Time.unscaledTime);
        long worldStarted=_performance.ElapsedTicks;
        var frame=new CombatFrame{Scene=_scene,Tick=++_tick,CameraZ=Camera.main!=null?Camera.main.transform.position.z:-10,Ortho=Camera.main!=null?Camera.main.orthographicSize:2.28f,
            Elapsed=_game.SurvivedSeconds,Phase=_stateMachine!=null?_stateMachine.CurrentStateName:(_game.IsPaused?"Paused":"Playing")};
        if(ScriptedBattleCamera&&Camera.main!=null){var pos=Camera.main.transform.position;frame.ScriptedCamera=true;frame.CameraX=pos.x;frame.CameraY=pos.y;}
        frame.Players.Add(State(0,_hostHero));foreach(var h in _heroes)if(h.Value!=null)frame.Players.Add(State(h.Key,h.Value));
        var world=new List<WorldSprite>();
        CaptureGroundWarnings(frame);
        CaptureDamageDigits(world);
        if(Time.unscaledTime>=_nextCursorScan)
        {
            _nextCursorScan=Time.unscaledTime+.5f;
            _cursors.Clear();
            foreach(var manager in _cursorManagers.Values){
                if(manager==null||!manager.isActiveAndEnabled||manager._cursorIndicators==null)continue;
                foreach(var cursor in manager._cursorIndicators.Values)if(cursor!=null)_cursors.Add(cursor);
            }
            _cursorParts.Clear();
            foreach(var cursor in _cursors)
                foreach(var part in cursor.GetComponentsInChildren<SpriteRenderer>(true))_cursorParts.Add(part.GetInstanceID());
        }
        foreach(var cursor in _cursors)
        {
            if(cursor==null||!cursor.gameObject.activeInHierarchy||cursor.Target==null||!cursor.Target.activeInHierarchy)continue;
            var icon=cursor.Data?.IconSprite!=null?cursor._IconRenderer:cursor._QuestionMarkRenderer;
            var at=cursor.Target.transform.position+(cursor.Data?.OnScreenCursorOffset??Vector3.zero);
            void Part(SpriteRenderer part,int role){
                if(part==null||part.sprite==null)return;
                var state=SpriteState(part);
                state.X=at.x;state.Y=at.y;state.Flip|=4;state.Width=role;state.CursorProportion=cursor.Data?.CursorProportionOfScreenFromCenter??.45f;
                if(cursor._OffScreenCursorRenderer!=null&&cursor._OffScreenCursorAnchor!=null)
                    state.Height=Vector2.Distance(cursor._OffScreenCursorRenderer.transform.position,cursor._OffScreenCursorAnchor.position);
                world.Add(new WorldSprite(state,at.x,at.y,at.x,at.y,true));
            }
            Part(cursor._OnScreenRenderer,1);Part(cursor._OffScreenRenderer,2);
            Part(cursor._OffScreenCursorRenderer,3);Part(icon,0);
        }
        var heroRenderers=new HashSet<long>(_heroes.Values.Append(_hostHero).Where(h=>h!=null&&h._CharacterRenderer!=null).Select(h=>(long)h._CharacterRenderer.GetInstanceID()));
        float viewHalfWidth=frame.Ortho*Math.Max(4,Camera.main!=null?Camera.main.aspect:4)+1.5f,viewHalfHeight=frame.Ortho+1.5f;
        var viewCentres=frame.ScriptedCamera?new[]{new Vector3(frame.CameraX,frame.CameraY,0)}:peers.Select(GuestViewCentre).ToArray();
        foreach(var sprite in Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None))
        {
            if(sprite==null||!sprite.enabled||sprite.forceRenderingOff||sprite.sprite==null||!sprite.gameObject.activeInHierarchy||sprite.gameObject.layer==30)continue;
            if(_cursorParts.Contains(sprite.GetInstanceID()))continue;
            var bounds=sprite.bounds;
            bool essential=heroRenderers.Contains(sprite.GetInstanceID());
            if(sprite.name=="EnemyRenderer")frame.Enemies++;
            var min=bounds.min;
            var max=bounds.max;
            bool visibleToGuest=essential;
            foreach(var centre in viewCentres)
            {
                if(max.x>=centre.x-viewHalfWidth&&min.x<=centre.x+viewHalfWidth&&max.y>=centre.y-viewHalfHeight&&min.y<=centre.y+viewHalfHeight)
                {visibleToGuest=true;break;}
            }
            if(!visibleToGuest)continue;
            // Hierarchy/shader checks cross the IL2CPP boundary repeatedly.
            // Do them only for renderers a remote camera can actually see.
            if(!ReplicateSprite(sprite))continue;
            var rendered=SpriteState(sprite);if(essential)rendered.Flip|=64;
            world.Add(new WorldSprite(rendered,min.x,min.y,max.x,max.y,essential));
        }
        if(!results)CaptureCombatParticles(world,viewCentres,viewHalfWidth,viewHalfHeight);
        PublishFeedback(peers);
        _worldSprites=world.Count;
        _worldSentSprites=0;_worldRawBytes=0;
        foreach(int peer in _channel.Peers)
        {
            var centre=GuestViewCentre(peer);
            // Conservative 4:1 viewport plus an interpolation margin. Bounds
            // intersection retains large attacks whose pivot is off screen.
            var visible=WorldSnapshot.ForPeer(frame,world,frame.ScriptedCamera?frame.CameraX:centre.x,frame.ScriptedCamera?frame.CameraY:centre.y,viewHalfWidth,viewHalfHeight);
            if(!_sentAssets.TryGetValue(peer,out var sent))_sentAssets[peer]=sent=new HashSet<int>();
            foreach(var asset in _assetPackets)if(sent.Add(asset.Key))_channel.Send(peer,asset.Value);
            SendMapChanges(peer);
            if(!_sentEffects.TryGetValue(peer,out var effects))_sentEffects[peer]=effects=new HashSet<int>();
            foreach(var recipe in _effectRecipes)if(effects.Add(recipe.Key))_channel.Send(peer,recipe.Value);
            byte[] bytes=CombatWire.Frame(visible);
            _worldSentSprites=Math.Max(_worldSentSprites,visible.Sprites.Count);_worldRawBytes=Math.Max(_worldRawBytes,bytes.Length);
            _channel.Send(peer,bytes,true);
        }
        // Deletions are now queued on each peer's ordered reliable channel.
        // Retiring their history keeps long walks from growing the map cache.
        foreach(long retired in _retiredTiles)_tiles.Remove(retired);
        _retiredTiles.Clear();
        _worldTicks+=_performance.ElapsedTicks-worldStarted;
    }
    private bool _awaitingReport,_showingReport;
    private float _nextReport,_reportDeadline;
    private bool TickBattleReport()
    {
        if(!_awaitingReport)return false;
        if(Time.unscaledTime<_nextReport)return _showingReport||_game==null;
        _nextReport=Time.unscaledTime+.2f;
        Transform? root=NativeMenuIndex.Page<Game::Wilson.UI.WSGameOverPage>()?.transform;
        if(root==null)root=Object.FindObjectOfType<Game::VampireSurvivors.UI.WSBattleReportUnlocksPage>()?.transform;
        if(root==null)root=Object.FindObjectOfType<Game::VampireSurvivors.UI.WSBattleReportRecapPage>()?.transform;
        if(root==null)root=Object.FindObjectOfType<Game::Wilson.UI.WSUIPowerUpsPage>()?.transform;
        if(root==null)root=Object.FindObjectOfType<Game::Wilson.UI.WSMainMenuPage>()?.transform;
        if(root==null){_showingReport=false;
            if(_game!=null&&_game.gameObject.activeInHierarchy&&Time.unscaledTime<_reportDeadline)return false;
            if(Time.unscaledTime<_reportDeadline)return true;
            foreach(int peer in _channel!.Peers)_channel.Send(peer,CombatWire.End(_scene));
            _runActive=false;_awaitingReport=false;return true;
        }
        _showingReport=true;_reportDeadline=Time.unscaledTime+1.5f;
        foreach(int peer in _channel!.Peers)
        {
            var bytes=_hud.CaptureReport(_scene,peer,root,HudAsset,_choices);
            if(bytes==null)continue;
            if(!_sentAssets.TryGetValue(peer,out var sent))_sentAssets[peer]=sent=new HashSet<int>();
            foreach(var asset in _assetPackets)if(sent.Add(asset.Key))_channel.Send(peer,asset.Value);
            _channel.Send(peer,bytes,true);
        }
        SendFallback();return true;
    }
    private void NewScene(GM game)
    {
        NativeMenuIndex.Clear();
        _introBoss=null;_bossEnding=false;_awaitingBombardment=false;_nextEmitterScan=0;
        _publishedRoster.Clear();_nextRoster=0;_awaitingReport=false;_showingReport=false;
        _savedKits.Clear();_heroIdentities.Clear();
        ClearDowned();_revivalOverlay.Clear();_hostHero=game.PlayerOne;
        ResetFeedback();
        _game=game;_runActive=true;_runPartySize=0;_scene=DateTime.UtcNow.Ticks;_heroes.Clear();_inputs.Clear();_floorTracks.Clear();_pendingMapChanges.Clear();_retiredTiles.Clear();_tiles.Clear();_spawnRetry.Clear();
        _hud.Clear();_reviveProgress.Clear();
        _coverProps.Clear();_coverSets.Clear();_cursorManagers.Clear();
        foreach(var prop in Object.FindObjectsByType<Prop>(FindObjectsInactive.Include,FindObjectsSortMode.None))TrackCoverProp(prop);
        foreach(var set in Object.FindObjectsByType<Tileset>(FindObjectsInactive.Include,FindObjectsSortMode.None))TrackCoverSet(set);
        foreach(var manager in Object.FindObjectsByType<CursorManager>(FindObjectsInactive.Include,FindObjectsSortMode.None))TrackCursorManager(manager);
        PrepareFlameTextures();
        _tileKeys.Clear();StartMapScan();
        _stateMachine=Resources.FindObjectsOfTypeAll<StateMachine>().FirstOrDefault(s=>s.GameplayManager!=null&&s.GameplayManager.Pointer==game.Pointer);
        Plugin.Logger.LogInfo("Combat host scene ready: "+game.gameObject.scene.name);
    }
    private void StartMapScan()
    {
        _mapRegions.Clear();_scannedTileKeys.Clear();
        var tiling=_game?._stage?.TilingTileset;
        var pool=tiling!=null?tiling.GetTotalBounds():default;
        // Four native maps form a repeating 2x2 pool. Do not repeat finite
        // maps or assume the axis of two-map corridor stages.
        float periodX=tiling!=null&&tiling.Tiles.Count==4?pool.size.x:0;
        float periodY=tiling!=null&&tiling.Tiles.Count==4?pool.size.y:0;
        float halfHeight=(Camera.main!=null?Camera.main.orthographicSize:2.28f)+2;
        float halfWidth=halfHeight*Math.Max(2.4f,Camera.main!=null?Camera.main.aspect:2.4f);
        var centres=_heroes.Keys.Select(GuestViewCentre).ToList();
        if(centres.Count==0&&_hostHero!=null)centres.Add(_hostHero.transform.position);
        _mapScripted=ScriptedBattleCamera;
        if(_mapScripted&&Camera.main!=null){
            var cameraPosition=Camera.main.transform.position;
            centres.RemoveAll(p=>Vector2.Distance(p,cameraPosition)<1);centres.Add(cameraPosition);
            if(_introBoss!=null){
                var destination=_introBoss.transform.position;
                if(!centres.Any(p=>Vector2.Distance(p,destination)<1))centres.Add(destination);
            }
        }
        foreach(var map in Object.FindObjectsOfType<Tilemap>())
        {
            if(map==null||_game==null||map.gameObject.scene.handle!=_game.gameObject.scene.handle)continue;
            var renderer=map.GetComponent<TilemapRenderer>();
            if(renderer==null||!renderer.enabled||!map.gameObject.activeInHierarchy)continue;
            var bounds=map.cellBounds;
            var lower=map.CellToWorld(new Vector3Int(bounds.xMin,bounds.yMin,0));
            var upper=map.CellToWorld(new Vector3Int(bounds.xMax,bounds.yMax,0));
            foreach(var p in centres)
            {
                foreach(int wrapX in MapRepeats.Axis(Math.Min(lower.x,upper.x),Math.Max(lower.x,upper.x),p.x-halfWidth,p.x+halfWidth,periodX))
                foreach(int wrapY in MapRepeats.Axis(Math.Min(lower.y,upper.y),Math.Max(lower.y,upper.y),p.y-halfHeight,p.y+halfHeight,periodY))
                {
                var offset=new Vector3(wrapX*periodX,wrapY*periodY,0);
                int xMin=int.MaxValue,yMin=int.MaxValue,xMax=int.MinValue,yMax=int.MinValue;
                foreach(float dx in new[]{-halfWidth,halfWidth})foreach(float dy in new[]{-halfHeight,halfHeight})
                {
                    var cell=map.WorldToCell(p-offset+new Vector3(dx,dy,0));
                    xMin=Math.Min(xMin,cell.x-2);yMin=Math.Min(yMin,cell.y-2);
                    xMax=Math.Max(xMax,cell.x+3);yMax=Math.Max(yMax,cell.y+3);
                }
                xMin=Math.Max(xMin,bounds.xMin);yMin=Math.Max(yMin,bounds.yMin);
                xMax=Math.Min(xMax,bounds.xMax);yMax=Math.Min(yMax,bounds.yMax);
                if(xMax<=xMin||yMax<=yMin)continue;
                // Schedule the floor beneath each guest before the overscan margin.
                for(int y=yMin;y<yMax;y+=8)for(int x=xMin;x<xMax;x+=8)
                {
                    int w=Math.Min(8,xMax-x),h=Math.Min(8,yMax-y);
                    var block=new BoundsInt(x,y,0,w,h,1);
                    var centre=map.GetCellCenterWorld(new Vector3Int(x+w/2,y+h/2,0))+offset;
                    float dx=(centre.x-p.x)/halfWidth,dy=(centre.y-p.y)/halfHeight;
                    _mapRegions.Add(new MapRegion{Map=map,Bounds=block,Priority=dx*dx+dy*dy,
                        Id=map.GetInstanceID(),Layer=renderer.sortingLayerID,Order=renderer.sortingOrder,Scale=map.transform.lossyScale,Color=map.color,
                        Origin=map.transform.position,Offset=offset,WrapX=wrapX,WrapY=wrapY});
                }
                }
            }
        }
        _mapRegions.Sort((a,b)=>a.Priority.CompareTo(b.Priority));
        _tilemapIndex=0;_mapDone=_mapRegions.Count==0;_nextMapScan=Time.unscaledTime+.25f;
        if(!_mapDone){_tileX=_mapRegions[0].Bounds.xMin;_tileY=_mapRegions[0].Bounds.yMin;}
    }
    private sealed class SavedKit
    {
        internal Game::VampireSurvivors.Data.CharacterType Character;
        internal readonly Dictionary<Game::VampireSurvivors.Data.WeaponType,int> Weapons=new();
        internal readonly Dictionary<Game::VampireSurvivors.Data.WeaponType,int> Accessories=new();
    }
    private readonly Dictionary<string,SavedKit> _savedKits=new();
    private readonly Dictionary<int,string> _heroIdentities=new();
    private SavedKit CaptureKit(Hero hero)
    {
        var kit=new SavedKit{Character=hero.CharacterType};
        foreach(var item in hero.WeaponsManager.ActiveEquipment)kit.Weapons[item.Type]=item.Level;
        foreach(var item in hero.AccessoriesManager.ActiveEquipment)kit.Accessories[item.Type]=item.Level;
        return kit;
    }
    private void RestoreKit(Hero hero,SavedKit kit)
    {
        var starting=CaptureKit(hero);
        foreach(var type in starting.Weapons.Keys)
            if(!kit.Weapons.ContainsKey(type))_game!._weaponsFacade.RemoveWeapon(type,hero,true);
        foreach(var type in starting.Accessories.Keys)
            if(!kit.Accessories.ContainsKey(type))_game!._accessoriesFacade.RemoveAccessory(type,hero,true);
        foreach(var pair in kit.Weapons)
        {
            if(!hero.WeaponsManager.HasEquipmentOfType(pair.Key,false))_game!._weaponsFacade.AddWeapon(pair.Key,hero);
            var item=hero.WeaponsManager.GetWeaponByType(pair.Key,false);
            while(item!=null&&item.Level<pair.Value)
            {
                int level=item.Level;item.LevelUp(true);if(item.Level<=level)break;
            }
        }
        foreach(var pair in kit.Accessories)
        {
            if(!hero.AccessoriesManager.HasEquipmentOfType(pair.Key,false))_game!._accessoriesFacade.AddAccessory(pair.Key,hero,false);
            var item=hero.AccessoriesManager.GetAccessoryByType(pair.Key,false);
            while(item!=null&&item.Level<pair.Value)
            {
                int level=item.Level;item.LevelUp(true);if(item.Level<=level)break;
            }
        }
    }
    private sealed class FloorTrack
    {
        internal Vector2 Position,Previous,Retreat;
        internal float AttemptAt,RetryAt,LastAttempt;
        internal bool CanRetreat;
        internal Vector2 FirstAttempt;
        internal bool ChangedDirection;
    }
    private readonly Dictionary<int,FloorTrack> _floorTracks=new();
    private void CheckGuestFloor()
    {
        if(_game?._stage==null||_stateMachine==null||!_stateMachine.CurrentStateName.EndsWith("Playing",StringComparison.Ordinal)){
            foreach(var tracked in _floorTracks.Values)tracked.AttemptAt=0;
            return;
        }
        foreach(var pair in _heroes)
        {
            var hero=pair.Value;
            if(hero==null||hero._isDead){_floorTracks.Remove(pair.Key);continue;}
            Vector2 pos=hero.transform.position;float now=Time.unscaledTime;
            if(!_floorTracks.TryGetValue(pair.Key,out var track)||(pos-track.Position).sqrMagnitude>4)
                _floorTracks[pair.Key]=track=new FloorTrack{Position=pos,Previous=pos,Retreat=pos};
            if((pos-track.Position).sqrMagnitude>.0004f)
            {
                if((pos-track.Previous).sqrMagnitude>.0225f){
                    track.Retreat=track.Previous;track.Previous=pos;track.CanRetreat=true;
                }
                track.Position=pos;track.AttemptAt=0;continue;
            }
            if(!_inputs.TryGetValue(hero.Pointer,out var input)||input.Direction.sqrMagnitude<.1f||now-input.Time>.5f){if(now-track.LastAttempt>1.25f)track.AttemptAt=0;continue;}
            track.LastAttempt=now;
            if(track.AttemptAt==0){track.AttemptAt=now;track.FirstAttempt=input.Direction;track.ChangedDirection=false;}
            if(Vector2.Dot(track.FirstAttempt,input.Direction)<.25f)track.ChangedDirection=true;
            if(now<track.RetryAt||now-track.AttemptAt<.65f)continue;
            if(!track.CanRetreat){
                if(track.ChangedDirection&&now-track.AttemptAt>1.5f&&_hostHero!=null&&!_hostHero._isDead){
                    PlaceGuest(hero,_hostHero.transform.position);_floorTracks.Remove(pair.Key);
                }
                continue;
            }
            // Only step back onto the player's own recent path, toward their input.
            Vector2 back=track.Retreat-pos;
            if(back.sqrMagnitude>.36f||(!track.ChangedDirection&&Vector2.Dot(back.normalized,input.Direction)<.35f))continue;
            PlaceGuest(hero,track.Retreat);track.Position=track.Previous=track.Retreat;
            track.CanRetreat=false;track.AttemptAt=0;track.RetryAt=now+1;
        }
    }
    private static void PlaceGuest(Hero hero,Vector2 floor)
    {
        hero.ForceSetPosition(floor);
        hero._lastWalkablePosition=floor;
    }
    private void SpawnRemote(int slot)
    {
        var main=_hostHero!;
        var multiplayer=Multiplayer.Instance;
        if(_game!.CoopConfig==null&&multiplayer!=null)_game.CoopConfig=multiplayer.CoopConfig;
        if(_game._coopChestRandomness==null)_game._coopChestRandomness=new Il2CppSystem.Collections.Generic.List<int>();
        // InitCharacter indexes the multiplayer roster while assigning its input.
        // Register the slot before invoking the factory, as native local co-op does.
        if(multiplayer==null)throw new InvalidOperationException("Multiplayer manager is unavailable.");
        for(int i=multiplayer.GetPlayers().Count;i<=slot;i++)
            multiplayer.AddPlayer(Rewired.ReInput.players.GetPlayer(i));
        // Use the native player factory: followers have different collision,
        // animation and progression rules and cannot stand in for human players.
        var chosen=(Game::VampireSurvivors.Data.CharacterType)_channel!.HeroFor(slot);
        var unlocked=main._playerOptions?.Config?.UnlockedCharacters;
        bool sameSetting=(int)chosen/100==(int)main.CharacterType/100;
        bool allowed=(int)chosen>=5000&&(int)chosen<5200&&sameSetting&&unlocked!=null&&unlocked.Contains(chosen);
        var identity=_channel.IdentityFor(slot);
        var saved=identity.Length>0&&_savedKits.TryGetValue(identity,out var kit)?kit:null;
        Hero hero;
        _watchPurchase=true;_purchased=IntPtr.Zero;
        try{hero=_game.GeneratePlayerCharacter(saved?.Character??(allowed?chosen:main.CharacterType),slot);}
        finally{_watchPurchase=false;}
        if(hero==null)throw new InvalidOperationException("The game did not create the remote hero.");
        if(_purchased!=hero.Pointer)_game.ApplyPurchasedPowerUpData(hero);
        _heroes[slot]=hero;
        if(!_game._characters.Contains(hero))_game._characters.Add(hero);
        ApplyPartyEquipmentLimits();
        _game.AddStartingWeapon(hero);
        hero.SetPermanentInvulnerability(false);hero.SetEnemyCollision(true);
        hero._PlayerIndex=slot;hero._player=Rewired.ReInput.players.GetPlayer(slot);
        if(main._playerOptions!=null)main._playerOptions.Config.SequentialChestMode=true;
        hero._outlineReferenceRenderer=hero._CharacterRenderer;
        main._outlineReferenceRenderer=main._CharacterRenderer;
        hero._multiplayerRevivalAllowed=true;main._multiplayerRevivalAllowed=true;
        if(hero._accessoriesManager==null)
            hero._accessoriesManager=hero.gameObject.GetComponent<Game::VampireSurvivors.Objects.CharacterAccessoriesManager>()
                ??hero.gameObject.AddComponent<Game::VampireSurvivors.Objects.CharacterAccessoriesManager>();
        hero.IsFollowerSharingPassives=false;hero.PlayerStatsSharedWithFollowedCharacter=false;
        hero.IsFollowerReactingToArcanas=false;
        hero.PickupMode=Game::VampireSurvivors.Objects.Characters.PickupMode.Normal;
        hero.ForceAllowFollowerOffscreen=true;hero.DisableFollowerWhenNaked=false;hero.TrackedByCamera=false;
        hero.CountsAsMainCharacterForRevivals=true;hero.ClearWorldSpaceMovementLimits();
        PlaceGuest(hero,main.transform.position);
        if(!_game._mainCharacters.Contains(hero))_game._mainCharacters.Add(hero);
        _game._coopChestRandomness.Clear();
        for(int i=0;i<_game._mainCharacters.Count;i++)_game._coopChestRandomness.Add(i);
        _game._coopChestRandomnessIndex=0;
        if(multiplayer!=null)
        {
            var player=hero._player;
            if(!multiplayer.GetPlayers().Contains(player))multiplayer.AddPlayer(player);
            multiplayer.AddCharacter(player,hero);
            multiplayer.AllowBlockInputAndUi=false;
            if(multiplayer.CoopConfig!=null)
            {
                multiplayer.CoopConfig._usePhysicalCameraBounds=false;
                multiplayer.CoopConfig._accessoryBonusMode=Game::VampireSurvivors.Framework.CoopConfig.AccessoryBonusMode.OwnerOnly;
                multiplayer.CoopConfig._shareEvolutionPassives=false;
                multiplayer.CoopConfig._blockWeaponsOwnedByOtherPlayers=false;
                multiplayer.CoopConfig._blockAccessoriesOwnedByOtherPlayers=false;
            }
        }
        _game._isMultiplayer=true;_heroes[slot]=hero;_inputs[hero.Pointer]=(Vector2.zero,Time.unscaledTime);
        if(saved!=null)RestoreKit(hero,saved);
        _heroIdentities[slot]=identity;
        Plugin.Logger.LogInfo("Remote combat hero spawned for slot "+slot);
    }
    private static void ArmRescuedAlly(Hero __result){
        var rt=Instance;
        if(rt?._channel?.IsHost!=true||rt._heroes.Count==0||__result==null||__result.IsRescueFollower)return;
        var weapons=__result.WeaponsManager;
        if(weapons!=null&&weapons.ShouldSkipWeaponUpdates)weapons.SetWeaponsActive(true);
    }
    private static bool KeepProjectileInGuestView(Game::VampireSurvivors.Objects.Projectiles.Projectile __instance)
    {
        var runtime=Instance;
        if(runtime?._runActive!=true||runtime._channel?.IsHost!=true||runtime._heroes.Count==0)return true;
        var camera=__instance._mainCamera;
        if(camera==null||!camera.orthographic)return true;
        var pos=__instance.transform.position;
        float halfHeight=camera.orthographicSize+.5f;
        float halfWidth=camera.orthographicSize*camera.aspect+.5f;
        foreach(var hero in runtime._heroes.Values)
        {
            if(hero==null||hero._isDead)continue;
            var centre=hero.transform.position;
            if(Math.Abs(pos.x-centre.x)<=halfWidth&&Math.Abs(pos.y-centre.y)<=halfHeight)return false;
        }
        return true;
    }
    private static int _regularSpawnDepth;
    private uint _spawnTurn;
    private static void EnterRegularSpawn()=>_regularSpawnDepth++;
    private static void LeaveRegularSpawn()=>_regularSpawnDepth--;
    private static void DistributeRegularSpawn(Stage __instance,ref Vector2 spawnPos,out Transform? __state)
    {
        __state=null;
        var runtime=Instance;
        if(_regularSpawnDepth==0||runtime?._runActive!=true||runtime._channel?.IsHost!=true||
            runtime._hostHero==null||runtime._heroes.Count==0)return;
        var camera=Camera.main;
        if(camera==null||!camera.orthographic)return;
        Vector2 centre=camera.transform.position;
        int count=runtime._hostHero._isDead?0:1;
        Span<Vector2> centres=stackalloc Vector2[4];
        if(count>0)centres[0]=centre;
        for(int slot=1;slot<=3;slot++)
        {
            if(!runtime._heroes.TryGetValue(slot,out var hero)||hero==null||hero._isDead)continue;
            Vector2 point=hero.transform.position;
            bool separate=true;
            for(int i=0;i<count;i++)
                if(Math.Abs(point.x-centres[i].x)<=camera.orthographicSize*camera.aspect&&
                   Math.Abs(point.y-centres[i].y)<=camera.orthographicSize){separate=false;break;}
            if(separate)centres[count++]=point;
        }
        if(count==0)return;
        Vector2 offset=centres[(int)(runtime._spawnTurn++%(uint)count)]-centre;
        if(offset.sqrMagnitude<.01f)return;
        Vector2 destination=centre+offset;
        Vector2 direction=(spawnPos-(Vector2)runtime._hostHero.transform.position).normalized;
        if(direction.sqrMagnitude<.01f)direction=Vector2.right;
        float halfHeight=camera.orthographicSize,halfWidth=halfHeight*camera.aspect;
        var tiling=__instance.TilingTileset;
        bool wraps=tiling!=null&&tiling.Tiles.Count==4;
        var bounds=wraps?tiling!.GetTotalBounds():default;
        bool checkGround=__instance.IsPointWithinSafeSpawnArea(spawnPos);
        for(int i=0;i<8;i++)
        {
            float angle=Mathf.Atan2(direction.y,direction.x)+i*Mathf.PI*.25f;
            Vector2 ray=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
            float radius=1f/Mathf.Max(Mathf.Abs(ray.x)/halfWidth,Mathf.Abs(ray.y)/halfHeight);
            Vector2 proposed=destination+ray*(radius+.25f);
            Vector2 sample=proposed;
            if(wraps&&bounds.size.x>0&&bounds.size.y>0)
                sample=new Vector2(bounds.min.x+Mathf.Repeat(proposed.x-bounds.min.x,bounds.size.x),
                    bounds.min.y+Mathf.Repeat(proposed.y-bounds.min.y,bounds.size.y));
            if(checkGround&&!__instance.IsPointWithinSafeSpawnArea(sample))continue;
            spawnPos=proposed;
            foreach(var hero in runtime._heroes.Values)
                if(hero!=null&&((Vector2)hero.transform.position-destination).sqrMagnitude<.01f){__state=hero.transform;break;}
            break;
        }
    }
    private static void TargetSpawnPlayer(GameObject __result,Transform? __state)
    {
        if(__state==null||__result==null)return;
        var enemy=__result.GetComponent<Enemy>();
        if(enemy!=null&&Instance!=null)
        {
            if(!enemy.FixedDirection)enemy.TargetTransform=__state;
            if(enemy.IsCullable){Instance._remoteSpawns[enemy.Pointer]=enemy;enemy.IsCullable=false;}
        }
    }
    private readonly Dictionary<IntPtr,Enemy> _remoteSpawns=new();
    private readonly List<IntPtr> _releaseSpawns=new();
    private float _nextSpawnCheck;
    private static void ReleaseSpawn(Enemy __instance)
    {
        if(Instance!=null&&Instance._remoteSpawns.Remove(__instance.Pointer))__instance.IsCullable=true;
    }
    private void ClearSpawnVisibility()
    {
        foreach(var enemy in _remoteSpawns.Values)if(enemy!=null)enemy.IsCullable=true;
        _remoteSpawns.Clear();
    }
    private void RefreshSpawnVisibility()
    {
        if(_remoteSpawns.Count==0||Time.unscaledTime<_nextSpawnCheck)return;
        _nextSpawnCheck=Time.unscaledTime+.25f;
        _releaseSpawns.Clear();
        foreach(var pair in _remoteSpawns)
        {
            var enemy=pair.Value;
            bool retained=false;
            // KeepEnemyNearGuest implements a Harmony prefix and returns false
            // when an enemy is inside a remote camera's retention rectangle.
            if(enemy!=null&&enemy.gameObject.activeInHierarchy&&!enemy.IsDead&&!KeepEnemyNearGuest(enemy,ref retained))continue;
            if(enemy!=null)enemy.IsCullable=true;
            _releaseSpawns.Add(pair.Key);
        }
        foreach(var id in _releaseSpawns)_remoteSpawns.Remove(id);
    }
    private static bool KeepEnemyNearGuest(Enemy element,ref bool __result)
    {
        var runtime=Instance;
        if(runtime?._runActive!=true||runtime._channel?.IsHost!=true||element==null||element.IsDead)return true;
        var pos=element.transform.position;
        var camera=Camera.main;
        if(camera==null)return true;
        float height=camera.orthographicSize+1.5f;
        float width=camera.orthographicSize*Math.Max(4,camera.aspect)+1.5f;
        foreach(var guest in runtime._heroes.Values)
        {
            if(guest==null||guest._isDead)continue;
            var d=guest.transform.position-pos;
            if(Math.Abs(d.x)<=width&&Math.Abs(d.y)<=height){__result=false;return false;}
        }
        return true;
    }
    private readonly Dictionary<IntPtr,Collider> _barricades=new();
    private readonly List<CursorIndicator> _cursors=new();
    private readonly HashSet<int> _cursorParts=new();
    private float _nextCursorScan;
    private readonly Dictionary<IntPtr,Prop> _coverProps=new();
    private readonly Dictionary<IntPtr,Tileset> _coverSets=new();
    private readonly Dictionary<IntPtr,CursorManager> _cursorManagers=new();
    private static void TrackCoverProp(Prop __instance){
        if(Instance is {} rt&&rt._channel?.IsHost==true&&__instance!=null)rt._coverProps[__instance.Pointer]=__instance;
    }
    private static void TrackCoverSet(Tileset __instance){
        if(Instance is {} rt&&rt._channel?.IsHost==true&&__instance!=null)rt._coverSets[__instance.Pointer]=__instance;
    }
    private static void TrackCursorManager(CursorManager __instance){
        if(Instance is {} rt&&rt._channel?.IsHost==true&&__instance!=null)rt._cursorManagers[__instance.Pointer]=__instance;
    }
    private float _nextBarricades;
    private void ClearBarricades()
    {
        foreach(var c in _barricades.Values)if(c._world!=null)c.destroy();
        _barricades.Clear();_coverCells.Clear();_lastEnemyCentre.Clear();_walkingEnemies=Array.Empty<Enemy>();
    }
    private void RefreshBarricades()
    {
        if(_heroes.Count==0){if(_barricades.Count>0)ClearBarricades();return;}
        if(Time.unscaledTime<_nextBarricades||_game?.scene?.physics?.world==null)return;
        _nextBarricades=Time.unscaledTime+1;
        var live=new HashSet<IntPtr>();_coverCells.Clear();
        foreach(var set in _coverSets.Values)
        {
            if(set==null||!set.gameObject.activeInHierarchy||set.gameObject.scene.handle!=_game.gameObject.scene.handle)continue;
            var groups=set.GetTileShapeCollisionGroups();
            if(groups!=null&&groups.TryGetValue(Game::VampireSurvivors.Objects.WallCollisionType.PlayerOnly,out var walls)&&walls!=null)
            {
                RegisterCover(walls.Pointer,walls.Cast<ArcadeColliderType>(),live);
                foreach(var obj in walls.getChildren())if(obj!=null)IndexCover(obj.body);
            }
            if(groups!=null&&groups.TryGetValue(Game::VampireSurvivors.Objects.WallCollisionType.Default,out var solid)&&solid!=null)
            {
                RegisterCover(solid.Pointer,solid.Cast<ArcadeColliderType>(),live);
                foreach(var obj in solid.getChildren())if(obj!=null)IndexCover(obj.body);
            }
            if(set._phaserTilemaps==null)continue;
            foreach(var map in set._phaserTilemaps)
                if(map!=null&&map._layer!=null&&(map._layer.name=="PlayerWall"||map._layer.name=="Wall")&&map.gameObject.activeInHierarchy)
                    RegisterCover(map.Pointer,map.Cast<ArcadeColliderType>(),live);
        }
        foreach(var tracked in _coverProps)
        {
            var prop=tracked.Value;if(prop==null){_coverProps.Remove(tracked.Key);continue;}
            if(!prop.gameObject.activeInHierarchy)continue;
            int type=(int)prop._destructibleType;
            if(!(type==5600||type>=5300&&type<=5307||type>=5700&&type<=5703||type>=6400&&type<=6404)||prop._isDead||prop.body==null||!prop.body._enable)continue;
            IndexCover(prop.body);
            RegisterCover(prop.Pointer,prop.Cast<ArcadeColliderType>(),live);
        }
        foreach(var id in _barricades.Keys.Where(id=>!live.Contains(id)).ToArray())
        {var c=_barricades[id];if(c._world!=null)c.destroy();_barricades.Remove(id);}
    }
    private readonly Dictionary<(int,int),List<Rect>> _coverCells=new();
    private readonly Dictionary<IntPtr,Vector2> _lastEnemyCentre=new();
    private Enemy[] _walkingEnemies=Array.Empty<Enemy>();
    private float _nextEnemyList;
    private void IndexCover(BaseBody? body)
    {
        if(body==null||!body._enable)return;
        var centre=body._center;var half=body._halfSize;
        if(half.x<=0||half.y<=0||half.x>20||half.y>20)return;
        var rect=new Rect(centre.x-half.x,centre.y-half.y,2*half.x,2*half.y);
        for(int x=Mathf.FloorToInt(rect.xMin-.5f);x<=Mathf.FloorToInt(rect.xMax+.5f);x++)
        for(int y=Mathf.FloorToInt(rect.yMin-.5f);y<=Mathf.FloorToInt(rect.yMax+.5f);y++){
            if(!_coverCells.TryGetValue((x,y),out var list))_coverCells[(x,y)]=list=new List<Rect>();
            list.Add(rect);
        }
    }
    private void BlockCoverCrossings()
    {
        if(_coverCells.Count==0)return;
        if(Time.unscaledTime>=_nextEnemyList){
            _nextEnemyList=Time.unscaledTime+.25f;_walkingEnemies=_game?._stage?.SpawnedEnemies?.ToArray()??Array.Empty<Enemy>();
            var active=_walkingEnemies.Where(e=>e!=null&&!e.IsDead).Select(e=>e.Pointer).ToHashSet();
            foreach(var key in _lastEnemyCentre.Keys.Where(k=>!active.Contains(k)).ToArray())_lastEnemyCentre.Remove(key);
        }
        foreach(var e in _walkingEnemies){
            if(e==null||e.IsDead||e.body==null||!e.body._enable)continue;
            var body=e.body;var centre=body._center;var current=new Vector2(centre.x,centre.y);
            bool seen=_lastEnemyCentre.TryGetValue(e.Pointer,out var previous);_lastEnemyCentre[e.Pointer]=current;
            if(!seen||(current-previous).sqrMagnitude>.36f||current==previous||!_coverCells.TryGetValue((Mathf.FloorToInt(current.x),Mathf.FloorToInt(current.y)),out var walls))continue;
            var p=current;var size=body._halfSize;
            foreach(var wall in walls){
                float x0=wall.xMin-size.x,x1=wall.xMax+size.x,y0=wall.yMin-size.y,y1=wall.yMax+size.y;
                if(p.y>y0&&p.y<y1){
                    if(previous.x<=x0&&p.x>x0)p.x=x0-.001f;
                    else if(previous.x>=x1&&p.x<x1)p.x=x1+.001f;
                }
                if(p.x>x0&&p.x<x1){
                    if(previous.y<=y0&&p.y>y0)p.y=y0-.001f;
                    else if(previous.y>=y1&&p.y<y1)p.y=y1+.001f;
                }
            }
            if(p==current)continue;
            var delta=new Unity.Mathematics.float2(p.x-current.x,p.y-current.y);
            e.position+=delta;
            body._position=new Unity.Mathematics.float2(p.x-size.x,p.y-size.y);body.updateCenter();
            _lastEnemyCentre[e.Pointer]=p;
        }
    }    private void RegisterCover(IntPtr id,ArcadeColliderType shape,HashSet<IntPtr> live)
    {
        live.Add(id);
        if(!_barricades.ContainsKey(id))
            _barricades[id]=_game!.scene.physics.world.addCollider(_game.Enemies.Cast<ArcadeColliderType>(),shape,null,null,null);
    }
    private void RemoveHero(int slot)
    {
        _floorTracks.Remove(slot);
        RestoreDowned(slot);_hud.Forget(slot);_reviveHeld.Remove(slot);_reviveProgress.Remove(slot);
        if(!_heroes.TryGetValue(slot,out var hero))return;
        _heroes.Remove(slot);
        if(hero==null)return;
        if(_heroIdentities.Remove(slot,out var identity)&&identity.Length>0&&_runActive)
        {
            try{_savedKits[identity]=CaptureKit(hero);}
            catch(Exception e){Plugin.Logger.LogWarning("Cannot snapshot disconnected gear: "+e.Message);}
        }
        _inputs.Remove(hero.Pointer);
        try
        {
            if(_game!=null){_game._mainCharacters.Remove(hero);_game._characters.Remove(hero);_game._isMultiplayer=_heroes.Count>0;}
            var multiplayer=Multiplayer.Instance;
            if(multiplayer!=null){multiplayer.RemoveCharacter(hero._player);multiplayer.AddPlayerForRemoval(hero._player);}
            var obsolete=hero.gameObject;
            hero.Despawn();
            if(obsolete!=null && obsolete.activeSelf)
            {
                // Phaser retains physics references until scene teardown. Keep
                // the native objects valid while retiring their simulation.
                hero.SetEnemyCollision(false);
                hero.WeaponsManager?.SetWeaponsActive(false);
                foreach(var part in obsolete.GetComponentsInChildren<PhaserGameObject>(true))
                    if(part.body!=null)part.body._enable=false;
                obsolete.SetActive(false);
            }
        }
        catch(Exception e){Plugin.Logger.LogWarning("Remote hero cleanup: "+e.Message);}
    }
    private static bool IndependentScreenMovement(Hero __instance,ref bool __result)
    {
        var runtime=Instance;
        if(runtime?._channel==null||!runtime._channel.IsHost||!runtime._runActive)return true;
        if(runtime._hostHero?.Pointer!=__instance.Pointer&&!runtime._heroes.Values.Any(h=>h!=null&&h.Pointer==__instance.Pointer))return true;
        // Native local co-op clamps humans to the shared camera even when its
        // physical boundary colliders are disabled. Only bypass this screen
        // constraint; retain native walkable areas, stage HardBounds and walls.
        __result=false;return false;
    }
    private static void CheckHealingTarget(Pickup __instance){
        var rt=Instance;if(rt?._channel?.IsHost!=true||rt._hostHero==null||rt._heroes.Count==0)return;
        var current=__instance.TargetPlayer;
        if(current!=null&&!current._isDead&&current.CurrentHp>0&&
            (current.Pointer==rt._hostHero.Pointer||rt._heroes.Values.Any(h=>h!=null&&h.Pointer==current.Pointer)))return;
        Hero? choice=null;float lowest=float.PositiveInfinity;
        foreach(var hero in rt._heroes.Values.Append(rt._hostHero)){
            if(hero==null||hero._isDead||hero.CurrentHp<=0)continue;
            float fraction=hero.CurrentHp/Math.Max(1f,hero.MaxHp());
            if(fraction<lowest){lowest=fraction;choice=hero;}
        }
        if(choice!=null)__instance.TargetPlayer=choice;
    }
    private static void RedirectHealingDrops(Hero unavailable){
        foreach(var drop in Object.FindObjectsOfType<Pickup>()){
            if(drop==null||!drop.GoToPlayer||drop.TargetPlayer?.Pointer!=unavailable.Pointer)continue;
            if(drop.PickupType!=Game::VampireSurvivors.Data.ItemType.LITTLEHEART&&drop.PickupType!=Game::VampireSurvivors.Data.ItemType.WS_BLOOD_DROP)continue;
            drop.GoToLowestHealthPlayer();
        }
    }
    private static bool _watchPurchase;
    private static IntPtr _purchased;
    private static void RecordPurchased(Hero __0){if(_watchPurchase)_purchased=__0.Pointer;}
    private static void BeforeFrenzon(Game::Wilson.Objects.Pickups.Frenzon __instance,out Hero? __state){__state=__instance._targetPlayer;}
    private static void ShareFrenzon(Hero? __state){
        var rt=Instance;if(rt?._channel?.IsHost!=true||rt._hostHero==null||__state==null)return;
        var source=Game::Wilson.Objects.Pickups.Frenzon.FrenzonStatusEffectEmitter.Cast<Status.IStatusEffectEmitter>();
        var type=Game::Wilson.Data.StatusEffectType.BERSERK;
        var effect=Status.StatusEffectHelper.GetExistingStatusEffect(__state.Cast<Status.IStatusEffectReceptive>(),type,source);
        if(effect==null)return;
        foreach(var hero in rt._heroes.Values.Append(rt._hostHero))
            if(hero!=null&&!hero._isDead&&hero.Pointer!=__state.Pointer)
                Status.StatusEffectHelper.AddOrUpdateStatusEffect(hero.Cast<Status.IStatusEffectReceptive>(),source,effect._data,null,false);
    }
    private static void ShareOnslaught()=>UpdateOnslaught(true);
    private static void EndOnslaught()=>UpdateOnslaught(false);
    private static void UpdateOnslaught(bool start){
        var rt=Instance;if(rt?._channel?.IsHost!=true||rt._hostHero==null)return;
        var source=Onslaught.OnslaughtStatusEffectEmitter.Cast<Status.IStatusEffectEmitter>();
        var type=Game::Wilson.Data.StatusEffectType.HASTENED;
        var party=rt._heroes.Values.Append(rt._hostHero).Where(h=>h!=null).ToArray();
        var native=start?party.Select(h=>Status.StatusEffectHelper.GetExistingStatusEffect(h.Cast<Status.IStatusEffectReceptive>(),type,source)).FirstOrDefault(effect=>effect!=null):null;
        foreach(var hero in party){
            var target=hero.Cast<Status.IStatusEffectReceptive>();
            if(!start)Status.StatusEffectHelper.RemoveAllStatusEffectsOfType(target,type,source);
            else if(native!=null&&!hero._isDead&&Status.StatusEffectHelper.GetExistingStatusEffect(target,type,source)==null)
                Status.StatusEffectHelper.AddOrUpdateStatusEffect(target,source,native._data,null,false);
        }
    }
    private bool _bossEnding,_awaitingBombardment;
    private float _bossDeathAt;
    private static void WatchBossEnding(Game::Wilson.Objects.Enemies.EnemyInvulnerableExtremisBoss __instance){
        BeginBossEnding();
        if(Instance is { } rt&&rt._bossEnding&&__instance.TryCast<Game::Wilson.Objects.Enemies.EnemyUncleanOne>()!=null){
            rt._awaitingBombardment=true;rt._bossDeathAt=Time.time;
        }
    }
    private void CheckBombardment(){
        if(!_awaitingBombardment||_game==null||_game.IsPaused)return;
        var eventManager=_game._ExterminatusManager;
        if(eventManager==null||eventManager._eventTimer!=null||eventManager._fadeScreenTimer!=null){_awaitingBombardment=false;return;}
        if(_game._canRunTickerTimer||Time.time-_bossDeathAt<3+eventManager._delayBeforeBombardmentStart)return;
        if(eventManager._delayTimer is { } delay&&!delay.IsDone){
            if(delay.IsPaused)delay.Resume();
            return;
        }
        _awaitingBombardment=false;
        _game.SummonStageEndEvent(true);
    }
    private static void BeginBossEnding(){if(Instance is { } rt&&rt._channel?.IsHost==true&&rt._runActive)rt._bossEnding=true;}
    private Extremis? _introBoss;
    private static void WatchBossIntro(Extremis __instance){
        if(Instance is { } rt&&rt._channel?.IsHost==true)rt._introBoss=__instance;
    }
    private bool ScriptedBattleCamera=>_bossEnding||(_introBoss!=null&&_introBoss.gameObject.activeInHierarchy&&
        _introBoss._introSequenceStarted&&!_introBoss.IntroSequenceFinished);
    private bool FreeMovement=>!ScriptedBattleCamera&&_stateMachine?.CurrentStateName.EndsWith("GameStatePlaying",StringComparison.Ordinal)==true;
    private static bool RemoteInput(Hero __instance)
    {
        var runtime=Instance;
        if(runtime?._channel==null||!runtime._channel.IsHost)return true;
        if(!runtime.FreeMovement)return true;
        if(!runtime._inputs.TryGetValue(__instance.Pointer,out var input))
        {
            if(runtime._hostHero==null||runtime._hostHero.Pointer!=__instance.Pointer||Application.isFocused)return true;
            input=(Vector2.zero,Time.unscaledTime);
        }
        var d=__instance._isDead||Time.unscaledTime-input.Time>.5f?Vector2.zero:input.Direction;
        __instance._lastPlayerInput=d;__instance._currentDirectionRaw=d;__instance._currentDirection=d;
        if(d.sqrMagnitude>.0001f)__instance.ForceLastMovementDirection(d,true);
        else __instance._walked=0;
        return false;
    }
    private void HudAction(int action,long token)
    {
        if(_channel==null||_channel.IsHost)return;
        if(action==101&&_hud.ShowingResults)return; // Only the host ends the report and advances the run.
        if(action==113){_channel.Send(0,new byte[]{10,113});return;}
        if((action==112||action==114)&&_hud.ShowingPause){
            using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
            writer.Write((byte)10);writer.Write((byte)action);writer.Write(_scene);writer.Write((int)token);_channel.Send(0,stream.ToArray());return;
        }
        if(action==109&&_hud.ShowingPause){CoopMenu.LeaveGuestRun();return;}
        if(action>=102&&action<=111&&_hud.ShowingPause){_channel.Send(0,new byte[]{10,(byte)action});return;}
        if(action>=97&&action<=100)_channel.Send(0,new byte[]{10,(byte)(100-action)});
        else if(_choices.Owner==_channel.LocalSlot)_choices.Submit(_channel,action,token);
        else if(action>=0&&action<8)_choices.Suggest(_channel,action,token);
    }
    private static void ActivateGoal(int graphicId)
    {
        var goals=Object.FindObjectOfType<Game::Wilson.UI.WSUnlocksPage>();if(goals==null)return;
        var graphic=goals.GetComponentsInChildren<UnityEngine.UI.Graphic>(false).FirstOrDefault(g=>g.GetInstanceID()==graphicId);
        if(graphic==null)return;
        var button=graphic.GetComponentInParent<UnityEngine.UI.Button>();
        if(button!=null&&button.IsInteractable()){button.onClick.Invoke();return;}
        graphic.GetComponentInParent<Game::Wilson.UI.WSUnlocksListItemUI>()?.Select();
    }
    private void RequestPause(byte control=0)
    {
        if(_game==null||_stateMachine==null)return;
        string state=_stateMachine.CurrentStateName;
        if(Object.FindObjectOfType<Game::VampireSurvivors.App.UI.WSDialoguePopup>() is { } dialogue){
            var close=dialogue._CloseButton?.GetActiveItem();
            if((control==111||control==0)&&close!=null&&close.IsInteractable()&&!dialogue._closeTriggered)close.onClick.Invoke();
            return;
        }
        if(Object.FindObjectOfType<Game::Wilson.UI.WSSimpleArmouryPopup>() is { } armory){
            if(control==111||control==0)Game::VampireSurvivors.PopupManager.ClosePopup(armory._ID);
            return;
        }
        var goals=Object.FindObjectOfType<Game::Wilson.UI.WSUnlocksPage>();
        if(goals!=null){
            if(control==111||control==0||control==104){
                var back=goals.GetComponentsInChildren<UnityEngine.UI.Button>(false).FirstOrDefault(b=>b.IsInteractable()&&b.name.IndexOf("Back",StringComparison.OrdinalIgnoreCase)>=0);
                if(back!=null)back.onClick.Invoke();
            }
            return;
        }
        var popup=Object.FindObjectOfType<Game::Wilson.UI.WSFullEquipmentPopup>();
        if(popup!=null){if(control==110||control==111||control==0)popup._CloseButton.GetActiveItem().onClick.Invoke();return;}
        if(state.IndexOf("Pause",StringComparison.OrdinalIgnoreCase)>=0||Object.FindObjectOfType<Game::Wilson.UI.WSPausePage>()!=null)
        {
            var pause=Resources.FindObjectsOfTypeAll<Game::Wilson.UI.WSPausePage>().FirstOrDefault(p=>p!=null&&p.gameObject.activeInHierarchy);
            if(pause!=null)
            {
                if(control==107){pause.SelectNextTab();return;}
                if(control==108){pause.SelectPreviousTab();return;}
                if(control==110){pause.OpenFullEquipmentModal();return;}
                if(control==2||control==3){
                    var map=pause._MapManager?.GetActiveItem();
                    if(map!=null&&map.isActiveAndEnabled){if(control==2)map.ZoomIn();else map.ZoomOut();}
                    return;
                }
                var button=control switch{0 or 111=>pause._ResumeButton?.GetActiveItem(),1=>pause._MapButton?.GetActiveItem(),
                    102=>pause._StatsButton?.GetActiveItem(),103=>pause._OptionsButton?.GetActiveItem(),104=>pause._UnlocksButton?.GetActiveItem(),
                    105=>pause._ArmoryButton?.GetActiveItem(),106=>pause._ArcanaButton?.GetActiveItem(),_=>null};
                if(button!=null&&button.isActiveAndEnabled&&button.IsInteractable())button.onClick.Invoke();
            }
            return;
        }
        if(control!=0||!state.EndsWith("GameStatePlaying",StringComparison.Ordinal))return;
        var page=Resources.FindObjectsOfTypeAll<Game::VampireSurvivors.MainGamePage>().FirstOrDefault(p=>p!=null&&p.gameObject.activeInHierarchy);
        if(page!=null&&page._PauseButton!=null)page._PauseButton.onClick.Invoke();
    }
    private void TickRevival()
    {
#if COOP_TEST
        TestRevivalInput();
#endif
        var players=new Dictionary<int,Hero>(_heroes){{0,_hostHero!}};
        foreach(var target in players)
        {
            var hero=target.Value;if(hero==null)continue;
            bool dead=hero._isDead||hero.CurrentHp<=0;
            if(!dead){RestoreDowned(target.Key);_reviveProgress.Remove(target.Key);continue;}
            if(_downed.TryGetValue(target.Key,out var downed)&&downed.Body!=null)
            {
                hero.ForceSetPosition(downed.Body.transform.position);
                if(hero._CharacterRenderer!=null)hero._CharacterRenderer.enabled=false;
                if(hero._DeathNoHurtRenderer!=null)hero._DeathNoHurtRenderer.enabled=false;
                if(hero._multiplayerRevivalUI!=null)hero._multiplayerRevivalUI.gameObject.SetActive(false);
            }
            bool holding=false;Vector2 rescueFloor=hero.transform.position;
            foreach(var rescuer in players)
            {
                if(rescuer.Key==target.Key||rescuer.Value==null||rescuer.Value._isDead||rescuer.Value.CurrentHp<=0)continue;
                if(Vector2.Distance(rescuer.Value.transform.position,hero.transform.position)>1.25f)continue;
                bool interacting;
                if(rescuer.Key==0)interacting=Application.isFocused&&Input.GetKey(KeyCode.E);
                else interacting=_reviveHeld.TryGetValue(rescuer.Key,out var input)&&Time.unscaledTime-input.Time<.5f&&input.Held;
                if(interacting){holding=true;rescueFloor=rescuer.Value.transform.position;}
            }
#if COOP_TEST
            holding|=_testHolder==0&&Time.unscaledTime<_testHoldUntil&&target.Key!=0&&Vector2.Distance(_hostHero!.transform.position,hero.transform.position)<=1.25f;
#endif
            _reviveProgress.TryGetValue(target.Key,out float progress);
            progress=holding&&!_game!.IsPaused?Math.Min(1,progress+Time.unscaledDeltaTime/2):0;
            _reviveProgress[target.Key]=progress;
            if(progress<1)continue;
            var position=hero.transform.position;
            hero.Revive(.5f,true);if(target.Key==0)hero.ForceSetPosition(position);else PlaceGuest(hero,rescueFloor);
            PushRewardEnemies(new[]{(Vector2)hero.transform.position});
            RestoreDowned(target.Key);
            _reviveProgress[target.Key]=0;
            Plugin.Logger.LogInfo("Co-op ally revived: slot="+target.Key+" hp="+hero.CurrentHp);
        }
        _revivalOverlay.Update(players.Select(p=>State(p.Key,p.Value)).ToList(),0,Camera.main);
    }
    private static bool AllowNativeDeath(Hero __instance)
    {
        var runtime=Instance;
        if(runtime?._channel==null||!runtime._channel.IsHost||runtime._heroes.Count==0||runtime._hostHero==null)return true;
        int slot=__instance.Pointer==runtime._hostHero.Pointer?0:runtime._heroes.FirstOrDefault(p=>p.Value.Pointer==__instance.Pointer).Key;
        if(slot==0&&__instance.Pointer!=runtime._hostHero.Pointer)return true;
        if(runtime._bossEnding)return true;
        if(runtime._downed.ContainsKey(slot))return false;
        bool survivor=runtime._heroes.Values.Append(runtime._hostHero).Any(p=>p!=null&&p.Pointer!=__instance.Pointer&&!p._isDead&&p.CurrentHp>0);
        if(!survivor){
            runtime._awaitingReport=true;
            runtime._reportDeadline=Time.unscaledTime+8;
            return true;
        }
        var source=__instance._CharacterRenderer;
        if(source==null||source.sprite==null)return true;
        var body=new GameObject("Coop-Fallen-Player-"+slot).AddComponent<SpriteRenderer>();
        body.sprite=source.sprite;body.flipX=source.flipX;body.color=new Color(.65f,.65f,.65f,1);
        var shader=Shader.Find("Sprites/Default");if(shader!=null)body.sharedMaterial=new Material(shader);
        body.sortingLayerID=source.sortingLayerID;body.sortingOrder=source.sortingOrder;
        body.transform.position=__instance.transform.position;body.transform.localScale=source.transform.lossyScale;
        body.transform.rotation=Quaternion.Euler(0,0,90);
        var downed=new DownedHero{Hero=__instance,Body=body,RendererEnabled=source.enabled,AnimationEnabled=__instance._spriteAnimation!=null&&__instance._spriteAnimation.enabled,TrailEnabled=__instance._spriteTrail!=null&&__instance._spriteTrail.enabled};
        if(__instance._spriteTrail!=null){__instance._spriteTrail.setVisible(false);__instance._spriteTrail.enabled=false;}
        foreach(var renderer in __instance.GetComponentsInChildren<SpriteRenderer>(true)
            .Concat(new[]{source,__instance._DeathNoHurtRenderer}).Where(r=>r!=null).GroupBy(r=>r.Pointer).Select(g=>g.First()))
        {downed.Renderers.Add((renderer,renderer.enabled,renderer.forceRenderingOff));renderer.forceRenderingOff=true;runtime._downedRenderers.Add(renderer.Pointer);renderer.enabled=false;}
        runtime._downed[slot]=downed;
        __instance.CurrentHp=0;__instance._isDead=true;__instance.SetEnemyCollision(false);
        RedirectHealingDrops(__instance);
        __instance._multiplayerRevivalAllowed=false;
        __instance._currentDirection=Vector2.zero;__instance._currentDirectionRaw=Vector2.zero;__instance._lastPlayerInput=Vector2.zero;
        __instance.WeaponsManager.SetWeaponsActive(false);
        source.enabled=false;if(__instance._DeathNoHurtRenderer!=null)__instance._DeathNoHurtRenderer.enabled=false;
        if(__instance._spriteAnimation!=null)__instance._spriteAnimation.enabled=false;
        Plugin.Logger.LogInfo("Co-op downed: slot="+slot+"; native final-death cinematic deferred while ally lives.");
        return false;
    }
    private void RestoreDowned(int slot)
    {
        if(!_downed.TryGetValue(slot,out var downed))return;
        if(downed.Hero!=null)
        {
            var hero=downed.Hero;
            if(hero._CharacterRenderer!=null)hero._CharacterRenderer.enabled=downed.RendererEnabled;
            if(hero._spriteAnimation!=null)hero._spriteAnimation.enabled=downed.AnimationEnabled;
            if(hero._spriteTrail!=null)hero._spriteTrail.enabled=downed.TrailEnabled;
            if(!hero._isDead&&hero.CurrentHp>0){hero.SetEnemyCollision(true);hero.WeaponsManager.SetWeaponsActive(true);hero._multiplayerRevivalAllowed=true;}
        }
        foreach(var item in downed.Renderers)if(item.Renderer!=null){item.Renderer.enabled=item.Enabled;item.Renderer.forceRenderingOff=item.ForcedOff;_downedRenderers.Remove(item.Renderer.Pointer);}
        if(downed.Body!=null){var material=downed.Body.sharedMaterial;Object.Destroy(downed.Body.gameObject);if(material!=null)Object.Destroy(material);}
        _downed.Remove(slot);
    }
    private void ClearDowned()
    {
        foreach(int slot in _downed.Keys.ToArray())RestoreDowned(slot);
        _downedRenderers.Clear();
    }
    private PlayerState State(int slot,Hero hero)
    {var p=hero.transform.position;_reviveProgress.TryGetValue(slot,out float progress);return new PlayerState{Slot=slot,Renderer=hero._CharacterRenderer!=null?hero._CharacterRenderer.GetInstanceID():0,Level=hero.Level,X=p.x,Y=p.y,Hp=hero.CurrentHp,MaxHp=hero.MaxHp(),Dead=hero._isDead||hero.CurrentHp<=0,ReviveProgress=progress};}
    private readonly Dictionary<int,Sprite> _hudSources=new();
    private readonly Queue<(int Peer,int Id)> _fallbacks=new();
    private readonly HashSet<(int Peer,int Id)> _requestedFallbacks=new();
    private readonly Dictionary<int,byte[]> _fallbackPackets=new();
    private readonly HashSet<int> _borrowedSprites=new();
    private readonly HashSet<int> _borrowedTextures=new();
    private readonly GuestSpriteLibrary _spriteLibrary=new();
    private int HudAsset(Sprite sprite)
    {
        int native=sprite.GetInstanceID();
        if(_assetIds.TryGetValue(native,out int existing)&&_assetPackets.ContainsKey(existing))return existing;
        string name=sprite.name??"",atlas=sprite.texture?.name??"";
        if(name.Length==0||name.Length>512||atlas.Length>512)return AssetId(sprite);
        int id=AssetId(sprite,false);
        var rect=sprite.rect;
        var reference=new HudSpriteReference(id,name,atlas,rect.x,rect.y,rect.width,rect.height,sprite.pivot.x,sprite.pivot.y,sprite.pixelsPerUnit);
        _hudSources[id]=sprite;_assetPackets[id]=reference.Encode();return id;
    }
    private void SendFallback()
    {
        if(_fallbacks.Count==0)return;
        var request=_fallbacks.Dequeue();
        if(!_hudSources.TryGetValue(request.Id,out var sprite)||sprite==null)return;
        if(!_fallbackPackets.TryGetValue(request.Id,out var bytes))
        {
            ExportAsset(sprite,true);
            if(!_fallbackPackets.TryGetValue(request.Id,out bytes))return;
        }
        _channel!.Send(request.Peer,bytes);
    }
    private void ApplyPartyEquipmentLimits()
    {
        // A disconnect must not increase capacity and a reconnect must not
        // remove somebody's gear. Retain this run's largest party size.
        _runPartySize=Math.Max(_runPartySize,Math.Min(4,1+(_channel?.Peers.Count()??0)));
        int slots=CoopRunRules.EquipmentSlots(_runPartySize);
        foreach(var hero in _heroes.Values.Append(_hostHero!))
        {
            if(hero==null)continue;
            bool changed=hero._maxWeaponCount!=slots||hero._maxAccessoryCount!=slots;
            hero._maxWeaponCount=slots;hero._maxAccessoryCount=slots;
            if(changed)
                foreach(var panel in Resources.FindObjectsOfTypeAll<Game::Wilson.UI.WSGameEquipmentPanel>())
                    if(panel!=null&&panel._characterController!=null&&panel._characterController.Pointer==hero.Pointer)
                    {panel.Rebuild();panel.UpdateBlockedAccessorySlots();NativeHud.NormalizeBlockedSlots(panel.gameObject);}
        }
    }
    private void SuppressCoopTrail(Hero hero)
    {
        if(hero==null||hero._spriteTrail==null)return;
        var trail=hero._spriteTrail;
        if(!_coopTrails.ContainsKey(trail.Pointer))_coopTrails[trail.Pointer]=(trail,trail.enabled);
        trail.setVisible(false);trail.enabled=false;
        if(trail._ghosts==null)return;
        foreach(var ghost in trail._ghosts)if(ghost!=null)
        {
            if(!_trailGhosts.ContainsKey(ghost.Pointer))_trailGhosts[ghost.Pointer]=(ghost,ghost.forceRenderingOff);
            ghost.forceRenderingOff=true;
        }
    }
    private void RestoreCoopTrails()
    {
        foreach(var item in _trailGhosts.Values)if(item.Renderer!=null)item.Renderer.forceRenderingOff=item.ForcedOff;
        foreach(var item in _coopTrails.Values)if(item.Trail!=null)item.Trail.enabled=item.Enabled;
        _trailGhosts.Clear();_coopTrails.Clear();
    }
    private bool ReplicateSprite(SpriteRenderer sprite)
    {
        if(_trailGhosts.ContainsKey(sprite.Pointer))return false;
        if(_downedRenderers.Contains(sprite.Pointer))return false;
        if(sprite.GetComponentInParent<Canvas>()!=null)return false;
        string name=sprite.name;
        // Native afterimages fade through their material. Replicating them with
        // the guest's unlit material leaves opaque standing copies when paused.
        if(name.StartsWith("Prefab Trail",StringComparison.Ordinal))return false;
        if(name.IndexOf("Debug",StringComparison.OrdinalIgnoreCase)>=0||name.IndexOf("Bounds",StringComparison.OrdinalIgnoreCase)>=0||name.IndexOf("Fader",StringComparison.OrdinalIgnoreCase)>=0||name.IndexOf("Blackout",StringComparison.OrdinalIgnoreCase)>=0)return false;
        if(_game!=null&&_hostHero!=null&&_hostHero._multiplayerIndicator!=null&&sprite.Pointer==_hostHero._multiplayerIndicator.Pointer)return false;
        foreach(var hero in _heroes.Values)if(hero!=null&&hero._multiplayerIndicator!=null&&sprite.Pointer==hero._multiplayerIndicator.Pointer)return false;
        var material=sprite.sharedMaterial;string shader=material!=null&&material.shader!=null?material.shader.name:"";
        if(shader.IndexOf("Mask",StringComparison.OrdinalIgnoreCase)>=0)return false;
        return true;
    }
    private readonly Dictionary<(int Texture,int X,int Y,int W,int H),Sprite> _effectSprites=new();
    private Sprite? TextureRegion(Texture2D tex,Rect uv)
    {
        int x=Mathf.Clamp(Mathf.RoundToInt(uv.x*tex.width),0,tex.width-1);
        int y=Mathf.Clamp(Mathf.RoundToInt(uv.y*tex.height),0,tex.height-1);
        int w=Mathf.Clamp(Mathf.RoundToInt(uv.width*tex.width),1,tex.width-x);
        int h=Mathf.Clamp(Mathf.RoundToInt(uv.height*tex.height),1,tex.height-y);
        var key=(tex.GetInstanceID(),x,y,w,h);
        if(!_effectSprites.TryGetValue(key,out var sprite)||sprite==null){
            if(_effectSprites.Count>=2048)return null;
            sprite=Sprite.Create(tex,new Rect(x,y,w,h),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect);
            sprite.hideFlags=HideFlags.DontUnloadUnusedAsset;_effectSprites[key]=sprite;
        }
        return sprite;
    }
    private LineRenderer[] _lines=Array.Empty<LineRenderer>();
    private TrailRenderer[] _trails=Array.Empty<TrailRenderer>();
    private void CaptureRibbons(List<WorldSprite> world,Vector3[] centres,float width,float height)
    {
        int budget=128;
        void Capture(Renderer renderer,int count,Func<int,Vector3> get,float firstWidth,float lastWidth,Color first,Color last,bool local)
        {
            if(count<2||budget==0||!renderer.enabled)return;
            var bounds=renderer.bounds;
            if(!centres.Any(c=>Math.Abs(c.x-bounds.center.x)<=width+bounds.extents.x&&Math.Abs(c.y-bounds.center.y)<=height+bounds.extents.y))return;
            var mat=renderer.sharedMaterial;var tex=mat?.mainTexture?.TryCast<Texture2D>();
            if(tex==null)return;
            var uv=new Rect(0,0,1,1);
            int rectId=Game::VampireSurvivors.App.Tools.RenderingExtensions.s_atlasRectTrailRectPropertyID;
            if(rectId!=0&&mat!.HasProperty(rectId)){
                renderer.GetPropertyBlock(_worldProperties);
                var rect=_worldProperties.GetVector(rectId);
                if(rect.z<=0||rect.w<=0)rect=mat.GetVector(rectId);
                if(rect.z>0&&rect.w>0)uv=new Rect(rect.x,rect.y,rect.z,rect.w);
            }
            var sprite=TextureRegion(tex,uv);if(sprite==null)return;
            int steps=Math.Min(24,count-1);var a=get(0);if(local)a=renderer.transform.TransformPoint(a);
            for(int i=1;i<=steps&&budget>0;i++)
            {
                var b=get(i*(count-1)/steps);if(local)b=renderer.transform.TransformPoint(b);
                var d=b-a;var mid=(a+b)*.5f;float t=(i-.5f)/steps;
                float thickness=Mathf.Lerp(firstWidth,lastWidth,t);
                if(d.sqrMagnitude>.000001f&&thickness>.00001f)
                {
                    long id=((long)(uint)renderer.GetInstanceID()<<32)|(uint)i;
                    var state=new RenderState{Id=id,Asset=AssetId(sprite),X=mid.x,Y=mid.y,Z=mid.z,Angle=Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,
                        Sx=d.magnitude*sprite.pixelsPerUnit/sprite.rect.width,Sy=thickness*sprite.pixelsPerUnit/sprite.rect.height,
                        Layer=renderer.sortingLayerID,Order=renderer.sortingOrder,Color=Pack(Color.Lerp(first,last,t))};
                    world.Add(new WorldSprite(state,Math.Min(a.x,b.x)-thickness,Math.Min(a.y,b.y)-thickness,Math.Max(a.x,b.x)+thickness,Math.Max(a.y,b.y)+thickness,false));budget--;
                }
                a=b;
            }
        }
        foreach(var line in _lines)if(line!=null&&line.gameObject.activeInHierarchy)
            Capture(line,line.positionCount,line.GetPosition,line.startWidth,line.endWidth,line.startColor,line.endColor,!line.useWorldSpace);
        foreach(var trail in _trails)if(trail!=null&&trail.gameObject.activeInHierarchy)
            Capture(trail,trail.positionCount,trail.GetPosition,trail.startWidth,trail.endWidth,trail.startColor,trail.endColor,false);
    }
    private Mesh? _particleMesh;
    private GameObject? _emitterStaging;
    private readonly Dictionary<int,string> _emitterKeys=new();
    private readonly Dictionary<string,ParticleSystem> _emitterTemplates=new(StringComparer.Ordinal);
    private readonly Dictionary<long,(ParticleSystem System,uint Seed,float Time)> _nativeEmitters=new();
    private readonly HashSet<uint> _nativeParticleSources=new();
    private float _nextTemplateRefresh;
    private static string EmitterKey(ParticleSystem system,ParticleSystemRenderer renderer)
    {
        var sheet=system.textureSheetAnimation;
        var sprite=sheet.enabled&&sheet.mode==ParticleSystemAnimationMode.Sprites&&sheet.spriteCount>0?sheet.GetSprite(0):null;
        // Pooled parents have numbered suffixes; material and sheet distinguish
        // identically named systems used by different attacks.
        string Clean(string name)=>name.Split('#')[0].Replace("(Clone)","").Trim();
        return string.Join("|",Clean(system.name),IsFlameEmitter(system.name)?"":Clean(system.transform.parent?.name??""),renderer.sharedMaterial?.name,sprite?.name,renderer.renderMode);
    }
    private float _nextParticleSync;

    private int EmitterRecipe(ParticleSystem system,ParticleSystemRenderer renderer)
    {
        int id=renderer.GetInstanceID();
        if(_effectRecipes.ContainsKey(id))return id;
        string key=EmitterKey(system,renderer);
        if(key.Length>512)return 0;
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        writer.Write((byte)24);writer.Write(id);writer.Write(key);_effectRecipes[id]=stream.ToArray();
        return id;
    }
    private void CaptureEmitter(List<WorldSprite> world,ParticleSystem system,ParticleSystemRenderer renderer,Bounds bounds,ref int syncBudget)
    {
        int id=renderer.GetInstanceID();
        int recipe=EmitterRecipe(system,renderer);
        if(recipe==0)return;
        var t=system.transform;var pos=t.position;var scale=t.lossyScale;var rotation=t.eulerAngles;
        var state=new RenderState{Id=id,Effect=recipe,DrawMode=3,X=pos.x,Y=pos.y,Z=pos.z,Sx=scale.x,Sy=scale.y,Height=Math.Abs(scale.z),
            Angle=rotation.z,OutlineWidth=rotation.x,TintStrength=rotation.y,Color=system.randomSeed,Tint=(uint)system.GetInstanceID(),
            Width=system.time,Layer=renderer.sortingLayerID,Order=renderer.sortingOrder};
        int count=system.particleCount;
        var samples=_particleBuffer;
        if(count>0&&count<=samples.Length&&count<=syncBudget){
            int n=system.GetParticles(samples);state.Particles=new ParticleSample[n];syncBudget=Math.Max(0,syncBudget-n);
            for(int i=0;i<n;i++){
                var p=samples[i];var x=p.position;var v=p.velocity;var a=p.m_Rotation;var s=p.m_StartSize;
                state.Particles[i]=new ParticleSample(x.x,x.y,x.z,v.x,v.y,v.z,a.x,a.y,a.z,s.x,s.y,s.z,
                    Math.Clamp(p.remainingLifetime,0f,999999f),Math.Clamp(p.startLifetime,.001f,999999f),Pack(p.startColor),p.m_RandomSeed);
            }
        }
        world.Add(new WorldSprite(state,bounds.min.x,bounds.min.y,bounds.max.x,bounds.max.y,false));
    }
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void ApplyEmitters(CombatFrame frame)
    {
        _nativeParticleSources.Clear();
        var live=new HashSet<long>();
        foreach(var state in frame.Sprites){
            if(state.DrawMode!=3||!GuestVisualAssets.Ready||!_emitterKeys.TryGetValue(state.Effect,out var key))continue;
            bool created=!_nativeEmitters.TryGetValue(state.Id,out var previous)||previous.System==null;
            var system=previous.System;
            if(created){
                if(!_emitterTemplates.ContainsKey(key)&&Time.unscaledTime>=_nextTemplateRefresh){
                    _nextTemplateRefresh=Time.unscaledTime+8;
                    foreach(var candidate in Resources.FindObjectsOfTypeAll<ParticleSystem>()){
                        if(candidate==null||candidate.gameObject.layer==30)continue;
                        var renderer=candidate.GetComponent<ParticleSystemRenderer>();
                        if(renderer!=null)_emitterTemplates[EmitterKey(candidate,renderer)]=candidate;
                    }
                }
                if(!_emitterTemplates.TryGetValue(key,out var template)||template==null||_nativeEmitters.Count>=256)continue;
                // Clone only visual-only hierarchies. Weapon, AI or pickup code must
                // never run in the display scene. Mixed prefabs use sprite replication.
                var components=template.GetComponentsInChildren<Component>(true);
                if(components.Any(c=>c!=null&&c.TryCast<Transform>()==null&&c.TryCast<ParticleSystem>()==null&&c.TryCast<ParticleSystemRenderer>()==null))continue;
                if(_emitterStaging==null){_emitterStaging=new GameObject("Coop-Effects");_emitterStaging.SetActive(false);Object.DontDestroyOnLoad(_emitterStaging);}
                var obj=Object.Instantiate(template.gameObject,_emitterStaging.transform,false);
                obj.SetActive(false);
                for(int i=0;i<obj.transform.childCount;i++)obj.transform.GetChild(i).gameObject.SetActive(false);
                obj.layer=30;obj.transform.SetParent(null,false);Object.DontDestroyOnLoad(obj);
                system=obj.GetComponent<ParticleSystem>();
                var main=system.main;main.stopAction=ParticleSystemStopAction.None;main.cullingMode=ParticleSystemCullingMode.AlwaysSimulate;
                var collision=system.collision;collision.enabled=false;
                var r=obj.GetComponent<ParticleSystemRenderer>();r.sortingLayerID=state.Layer;r.sortingOrder=state.Order;
            }
            var tf=system!.transform;
            tf.position=new Vector3(state.X,state.Y,state.Z);tf.rotation=Quaternion.Euler(state.OutlineWidth,state.TintStrength,state.Angle);
            tf.localScale=new Vector3(state.Sx,state.Sy,state.Height);
            if(created)system.gameObject.SetActive(true);
            if(created||previous.Seed!=state.Color||state.Width+.1f<previous.Time){
                system.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
                system.useAutoRandomSeed=false;system.randomSeed=state.Color;
                float age=state.Width;
                if(system.main.loop&&age>system.main.duration*2&&system.main.duration>.01f)age=system.main.duration+age%system.main.duration;
                system.Simulate(Math.Min(age,8),false,true,false);system.Play(false);
            }
            if(frame.Phase.EndsWith("Playing",StringComparison.Ordinal)){if(system.isPaused)system.Play(false);}
            else if(system.isPlaying)system.Pause(false);
            if(state.Particles is { Length:>0 } points){
                var samples=points.Length>_particleBuffer.Length?_fallbackParticles:_particleBuffer;
                for(int i=0;i<points.Length;i++){
                    var q=points[i];var p=new ParticleSystem.Particle();
                    p.position=new Vector3(q.X,q.Y,q.Z);p.velocity=new Vector3(q.Vx,q.Vy,q.Vz);
                    p.rotation3D=new Vector3(q.Rx,q.Ry,q.Rz)*Mathf.Rad2Deg;p.startSize=q.Sx;p.m_StartSize=new Vector3(q.Sx,q.Sy,q.Sz);
                    p.startLifetime=q.Lifetime;p.remainingLifetime=q.Remaining;p.startColor=Unpack(q.Color);p.randomSeed=q.Seed;
                    samples[i]=p;
                }
                system.SetParticles(samples,points.Length);
            }
            live.Add(state.Id);_nativeParticleSources.Add(state.Tint);
            _nativeEmitters[state.Id]=(system,state.Color,state.Width);
        }
        foreach(long id in _nativeEmitters.Keys.Where(k=>!live.Contains(k)).ToArray()){
            var obsolete=_nativeEmitters[id].System;if(obsolete!=null)Object.Destroy(obsolete.gameObject);_nativeEmitters.Remove(id);
        }
    }
    private readonly Dictionary<long,(Mesh Geometry,MeshRenderer Renderer)> _flameMeshes=new();
    private readonly Stack<(Mesh Geometry,MeshRenderer Renderer)> _freeFlames=new();
    private readonly Dictionary<int,RenderTexture> _flameSamplers=new();
    private readonly Dictionary<int,(int Id,Rect Uv)> _flameAtlasIds=new();
    private readonly HashSet<long> _visibleFlames=new();
    private readonly Il2CppSystem.Collections.Generic.List<Vector3> _bakedPoints=new(128);
    private readonly Il2CppSystem.Collections.Generic.List<Vector2> _bakedUvs=new(128);
    private readonly Il2CppSystem.Collections.Generic.List<Color32> _bakedColors=new(128);
    private readonly Il2CppSystem.Collections.Generic.List<ushort> _bakedIndices=new(192);
    private NativeArrays.Il2CppStructArray<Vector3> _flamePositions=new(128);
    private NativeArrays.Il2CppStructArray<Vector2> _flameUvs=new(128);
    private NativeArrays.Il2CppStructArray<Color32> _flameColors=new(128);
    private NativeArrays.Il2CppStructArray<ushort> _flameTriangles=new(192);
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private (int Id,Rect Uv) FlameAtlas(ParticleSystem.TextureSheetAnimationModule sheet){
        var first=sheet.GetSprite(0);int key=first.GetInstanceID();
        if(_flameAtlasIds.TryGetValue(key,out var existing))return existing;
        var texture=first.texture;var rect=first.textureRect;
        for(int i=1;i<sheet.spriteCount;i++){
            var frame=sheet.GetSprite(i);if(frame==null||frame.texture!=texture)continue;
            var other=frame.textureRect;
            rect=Rect.MinMaxRect(Math.Min(rect.xMin,other.xMin),Math.Min(rect.yMin,other.yMin),Math.Max(rect.xMax,other.xMax),Math.Max(rect.yMax,other.yMax));
        }
        var uv=new Rect(rect.x/texture.width,rect.y/texture.height,rect.width/texture.width,rect.height/texture.height);
        var region=TextureRegion(texture,uv);
        if(region==null)return default;
        region.name=GuestSpriteLibrary.FlamePrefix+texture.width+"x"+texture.height+"/"+texture.name;
        return _flameAtlasIds[key]=(HudAsset(region),uv);
    }
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void CaptureFlame(List<WorldSprite> world,ParticleSystemRenderer renderer,ParticleSystem.TextureSheetAnimationModule sheet,Bounds bounds){
        if(Camera.main==null)return;
        _particleMesh??=new Mesh();
        _particleMesh.Clear();
        renderer.BakeMesh(_particleMesh,Camera.main,ParticleSystemBakeMeshOptions.BakeRotationAndScale|ParticleSystemBakeMeshOptions.BakePosition);
        int n=_particleMesh.vertexCount;
        if(n<4||n>8192)return;
        _particleMesh.GetVertices(_bakedPoints);_particleMesh.GetUVs(0,_bakedUvs);
        _particleMesh.GetColors(_bakedColors);_particleMesh.GetTriangles(_bakedIndices,0,false);
        int m=_bakedIndices.Count,colorCount=_bakedColors.Count;
        if(_bakedUvs.Count!=n||m==0||m>12288)return;
        var atlas=FlameAtlas(sheet);if(atlas.Id==0)return;
        var state=new RenderState{DrawMode=5,Id=renderer.GetInstanceID(),Asset=atlas.Id,Order=renderer.sortingOrder,Layer=renderer.sortingLayerID,
            X=bounds.center.x,Y=bounds.center.y,Z=bounds.center.z,Width=Math.Max(.01f,bounds.size.x+.04f),Height=Math.Max(.01f,bounds.size.y+.04f),Vertices=new FlameVertex[n],Indices=new ushort[m]};
        var points=((NativeArrays.Il2CppStructArray<Vector3>)_bakedPoints._items).AsSpan();
        var coordinates=((NativeArrays.Il2CppStructArray<Vector2>)_bakedUvs._items).AsSpan();
        var colors=((NativeArrays.Il2CppStructArray<Color32>)_bakedColors._items).AsSpan();
        ((NativeArrays.Il2CppStructArray<ushort>)_bakedIndices._items).AsSpan().Slice(0,m).CopyTo(state.Indices);
        for(int i=0;i<n;i++){
            var v=points[i];var u=coordinates[i];
            uint color=uint.MaxValue;
            if(colorCount==n){var c=colors[i];color=(uint)(c.r|(c.g<<8)|(c.b<<16)|(c.a<<24));}
            state.Vertices[i]=new FlameVertex(v.x,v.y,v.z,(u.x-atlas.Uv.x)/atlas.Uv.width,(u.y-atlas.Uv.y)/atlas.Uv.height,color);
        }
        world.Add(new WorldSprite(state,bounds.min.x,bounds.min.y,bounds.max.x,bounds.max.y,false));
    }
    private readonly HashSet<int> _flameAssets=new();
    private readonly Queue<int> _pendingFlameSamplers=new();
    private RenderTexture FlameSampler(int id,Sprite atlas){
        if(_flameSamplers.TryGetValue(id,out var sampler))return sampler;
        var source=atlas.texture;var rect=atlas.textureRect;
        sampler=new RenderTexture(Math.Max(1,(int)rect.width),Math.Max(1,(int)rect.height),0,RenderTextureFormat.ARGB32){filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
        var previous=RenderTexture.active;
        try{Graphics.Blit(source,sampler,new Vector2(rect.width/source.width,rect.height/source.height),new Vector2(rect.x/source.width,rect.y/source.height));}
        finally{RenderTexture.active=previous;}
        _flameSamplers[id]=sampler;return sampler;
    }
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private (Mesh Geometry,MeshRenderer Renderer) CreateFlameMesh(){
        var obj=new GameObject("Coop-Flame");obj.layer=30;Object.DontDestroyOnLoad(obj);
        var mesh=new Mesh();mesh.MarkDynamic();obj.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=obj.AddComponent<MeshRenderer>();renderer.sharedMaterial=_material;renderer.enabled=false;
        return (mesh,renderer);
    }
    private void WarmFlames(){
        if(_pendingFlameSamplers.Count>0){
            int id=_pendingFlameSamplers.Dequeue();
            if(_remoteAssets.TryGetValue(id,out var atlas)&&atlas!=null)FlameSampler(id,atlas);
        }
        if(_material!=null&&_freeFlames.Count+_flameMeshes.Count<24)_freeFlames.Push(CreateFlameMesh());
    }
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void DrawFlameMesh(RenderState state){
        if(!_remoteAssets.TryGetValue(state.Asset,out var atlas)||atlas==null||_material==null)return;
        _visibleFlames.Add(state.Id);
        if(!_flameMeshes.TryGetValue(state.Id,out var draw)){
            if(_freeFlames.Count>0)draw=_freeFlames.Pop();
            else draw=CreateFlameMesh();
            draw.Renderer.enabled=true;_flameMeshes[state.Id]=draw;
        }
        var sampler=FlameSampler(state.Asset,atlas);
        var vertices=state.Vertices!;
        if(_flamePositions.Length<vertices.Length){
            int capacity=Mathf.NextPowerOfTwo(vertices.Length);
            _flamePositions=new(capacity);_flameUvs=new(capacity);_flameColors=new(capacity);
        }
        var indices=state.Indices!;
        if(_flameTriangles.Length<indices.Length)_flameTriangles=new(Mathf.NextPowerOfTwo(indices.Length));
        var positions=_flamePositions.AsSpan();var uv=_flameUvs.AsSpan();var colours=_flameColors.AsSpan();
        for(int i=0;i<vertices.Length;i++){
            var v=vertices[i];positions[i]=new Vector3(v.X,v.Y,v.Z);
            uv[i]=new Vector2(v.U,v.V);
            colours[i]=new Color32((byte)v.Color,(byte)(v.Color>>8),(byte)(v.Color>>16),(byte)(v.Color>>24));
        }
        indices.AsSpan().CopyTo(_flameTriangles.AsSpan());
        var meshOut=draw.Geometry;meshOut.Clear();
        meshOut.SetVertices(_flamePositions,0,vertices.Length);
        meshOut.SetUVs(0,_flameUvs,0,vertices.Length);
        meshOut.SetColors(_flameColors,0,vertices.Length);
        meshOut.SetTriangles(_flameTriangles,0,indices.Length,0,true,0);
        _worldProperties.Clear();_worldProperties.SetTexture("_MainTex",sampler);draw.Renderer.SetPropertyBlock(_worldProperties);
        draw.Renderer.sortingLayerID=state.Layer;draw.Renderer.sortingOrder=state.Order;
    }
    private void RemoveFlame(long id){
        var draw=_flameMeshes[id];_flameMeshes.Remove(id);draw.Renderer.enabled=false;
        if(_freeFlames.Count<64)_freeFlames.Push(draw);
        else{Object.Destroy(draw.Renderer.gameObject);Object.Destroy(draw.Geometry);}
    }
    private void ClearEmitters(){
        foreach(long id in _flameMeshes.Keys.ToArray())RemoveFlame(id);
        while(_freeFlames.Count>0){var draw=_freeFlames.Pop();Object.Destroy(draw.Renderer.gameObject);Object.Destroy(draw.Geometry);}

        foreach(var sampler in _flameSamplers.Values){sampler.Release();Object.Destroy(sampler);}
        _flameSamplers.Clear();_flameAtlasIds.Clear();_pendingFlameSamplers.Clear();
        foreach(var id in _flameAssets)_pendingFlameSamplers.Enqueue(id);
        ClearGroundWarnings();
        foreach(var e in _nativeEmitters.Values)if(e.System!=null)Object.Destroy(e.System.gameObject);
        _nativeEmitters.Clear();_nativeParticleSources.Clear();_emitterTemplates.Clear();_nextTemplateRefresh=0;
        if(_emitterStaging!=null)Object.Destroy(_emitterStaging);_emitterStaging=null;
    }
    private readonly List<ParticleSystem> _combatEmitters=new();
    private readonly HashSet<int> _knownEmitters=new();
    private static void TrackFlamerProjectile(global::Wilson.FlamerProjectile __instance){
        if(Instance is not {} runtime||!runtime.SendingCombat)return;
        foreach(var emitter in __instance.GetComponentsInChildren<ParticleSystem>(true))
            if(emitter!=null&&runtime._knownEmitters.Add(emitter.GetInstanceID()))runtime._combatEmitters.Add(emitter);
    }
    private static void RefreshWeaponEmitters()
    {
        if(Instance is {} rt&&rt.SendingCombat)rt._nextEmitterScan=0;
    }
    private float _nextEmitterScan;
    private readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ParticleSystem.Particle> _fallbackParticles=new(128);
    private readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ParticleSystem.Particle> _particleBuffer=new(48);
    private Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ParticleSystem.Particle>? _salvoParticles;
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private static bool IsFlameEmitter(string name)=>
        name.StartsWith("PFX_Embers",StringComparison.Ordinal)||name.StartsWith("PFX_Flame",StringComparison.Ordinal)||name.StartsWith("HeavyFlamerVfx",StringComparison.Ordinal);
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void PrepareFlameTextures()
    {
        foreach(var system in Resources.FindObjectsOfTypeAll<ParticleSystem>()){
            if(system==null||!IsFlameEmitter(system.name))continue;

            var sheet=system.textureSheetAnimation;
            if(sheet.enabled&&sheet.mode==ParticleSystemAnimationMode.Sprites){
                if(sheet.spriteCount>0&&sheet.GetSprite(0) is {} sprite)FlameAtlas(sheet);
                continue;
            }
            var tex=system.GetComponent<ParticleSystemRenderer>()?.sharedMaterial?.mainTexture?.TryCast<Texture2D>();
            if(tex==null)continue;
            var region=TextureRegion(tex,new Rect(0,0,1,1));
            if(region!=null)AssetId(region);
        }
    }
    private void CaptureCombatParticles(List<WorldSprite> world,Vector3[] centres,float width,float height)
    {
        if(Time.unscaledTime>=_nextEmitterScan)
        {
            _nextEmitterScan=Time.unscaledTime+.20f;
            _lines=Object.FindObjectsByType<LineRenderer>(FindObjectsSortMode.None).Where(r=>r.gameObject.scene.handle==_game!.gameObject.scene.handle&&r.GetComponentInParent<Canvas>()==null).ToArray();
            _trails=Object.FindObjectsByType<TrailRenderer>(FindObjectsSortMode.None).Where(r=>r.gameObject.scene.handle==_game!.gameObject.scene.handle&&r.GetComponentInParent<Canvas>()==null).ToArray();
            _combatEmitters.Clear();_knownEmitters.Clear();
            foreach(var emitter in Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None)){
                if(emitter==null||emitter.gameObject.scene.handle!=_game!.gameObject.scene.handle||emitter.GetComponentInParent<Canvas>()!=null)continue;
                _combatEmitters.Add(emitter);_knownEmitters.Add(emitter.GetInstanceID());
            }
        }
        CaptureRibbons(world,centres,width,height);
        int budget=256,syncBudget=0;
        if(Time.unscaledTime>=_nextParticleSync){syncBudget=192;_nextParticleSync=Time.unscaledTime+.12f;}
        foreach(var emitter in _combatEmitters)
        {
            if(emitter==null||!emitter.gameObject.activeInHierarchy||emitter.particleCount==0)continue;
            var renderer=emitter.GetComponent<ParticleSystemRenderer>();
            if(renderer==null||!renderer.enabled)continue;
            var bounds=renderer.bounds;
            if(!centres.Any(c=>Math.Abs(bounds.center.x-c.x)<=width+bounds.extents.x&&Math.Abs(bounds.center.y-c.y)<=height+bounds.extents.y))continue;
            var sheet=emitter.textureSheetAnimation;
            int sprites=sheet.enabled&&sheet.mode==ParticleSystemAnimationMode.Sprites?sheet.spriteCount:0;
            // The native Ratling Gun generates this system at runtime. Its bullets
            // fill the warning lane and their positions are part of the attack.
            bool salvo=sprites>0&&sheet.GetSprite(0)?.name=="VFX_RattlingGun_Attack_Bullets";
            bool flame=IsFlameEmitter(emitter.name);
            if(flame&&sprites>0&&sheet.GetSprite(0)!=null){
                CaptureFlame(world,renderer,sheet,bounds);
                continue;
            }
            if(!salvo){
                if(!flame)CaptureEmitter(world,emitter,renderer,bounds,ref syncBudget);
                if(budget==0&&!flame)continue;
            }
            var tex=sprites==0?renderer.sharedMaterial?.mainTexture?.TryCast<Texture2D>():null;
            if(sprites==0&&(tex==null||tex.width<=2||tex.height<=2))continue;
            var buffer=emitter.particleCount>_particleBuffer.Length?_fallbackParticles:_particleBuffer;
            if(salvo){
                int required=emitter.particleCount;
                if(_salvoParticles==null||_salvoParticles.Length<required)
                    _salvoParticles=new(Math.Max(required,emitter.main.maxParticles));
                buffer=_salvoParticles;
            }
            int n=emitter.GetParticles(buffer);var main=emitter.main;
            Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector2>? uv=null;
            Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color32>? colours=null;
            Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>? vertices=null;
            if((sprites==0||flame)&&(renderer.renderMode==ParticleSystemRenderMode.Billboard||renderer.renderMode==ParticleSystemRenderMode.Stretch)&&Camera.main!=null){
                if(emitter.particleCount>2048)continue;
                if(_particleMesh==null)_particleMesh=new Mesh{hideFlags=HideFlags.DontUnloadUnusedAsset};
                _particleMesh.Clear();
                renderer.BakeMesh(_particleMesh,Camera.main,ParticleSystemBakeMeshOptions.BakeRotationAndScale|ParticleSystemBakeMeshOptions.BakePosition);
                if(_particleMesh.vertexCount!=emitter.particleCount*4)continue;
                vertices=_particleMesh.vertices;
                uv=_particleMesh.uv;colours=_particleMesh.colors32;
                if(uv==null||uv.Length<n*4)continue;
            }
            var particleEffect=new RenderState();if(!flame)CaptureShader(renderer,ref particleEffect,true);
            var basis=main.simulationSpace==ParticleSystemSimulationSpace.Local?emitter.transform:main.simulationSpace==ParticleSystemSimulationSpace.Custom?main.customSimulationSpace:null;
            var scaleMode=main.scalingMode;var particleScale=scaleMode==ParticleSystemScalingMode.Hierarchy?emitter.transform.lossyScale:scaleMode==ParticleSystemScalingMode.Local?emitter.transform.localScale:Vector3.one;
            var toWorld=basis!=null?basis.localToWorldMatrix:Matrix4x4.identity;
            var singleSprite=sprites==1?sheet.GetSprite(0):null;
            for(int i=0;i<n;i++)
            {
                var part=buffer[i];var point=toWorld.MultiplyPoint3x4(part.position);
                if(salvo){
                    bool visible=false;
                    foreach(var centre in centres)if(Math.Abs(centre.x-point.x)<=width+1&&Math.Abs(centre.y-point.y)<=height+1){visible=true;break;}
                    if(!visible)continue;
                }
                float life=Mathf.Clamp01(1-part.remainingLifetime/Math.Max(.001f,part.startLifetime));
                Sprite? sprite;
                if(singleSprite!=null)sprite=singleSprite;
                else if(sprites>0){
                    sprite=sheet.GetSprite(Mathf.Clamp((int)(life*sprites),0,sprites-1));
                    if(flame&&uv!=null){
                        var centre=(uv[i*4]+uv[i*4+1]+uv[i*4+2]+uv[i*4+3])*.25f;
                        for(int f=0;f<sprites;f++){
                            var candidate=sheet.GetSprite(f);
                            if(candidate!=null&&candidate.textureRect.Contains(new Vector2(centre.x*candidate.texture.width,centre.y*candidate.texture.height))){sprite=candidate;break;}
                        }
                    }
                }
                else if(uv!=null){
                    var min=uv[i*4];var max=min;
                    for(int j=1;j<4;j++){var corner=uv[i*4+j];min=Vector2.Min(min,corner);max=Vector2.Max(max,corner);}
                    if(max.x<=min.x||max.y<=min.y)continue;
                    sprite=TextureRegion(tex!,Rect.MinMaxRect(min.x,min.y,max.x,max.y));
                }
                else sprite=TextureRegion(tex!,new Rect(0,0,1,1));
                if(sprite==null)continue;

                float particleSize=part.GetCurrentSize(emitter);
                float size=particleSize*Math.Abs(particleScale.x);
                float angle=(basis!=null?basis.eulerAngles.z:0)-part.m_Rotation.z*Mathf.Rad2Deg, sy=particleSize*Math.Abs(particleScale.y);
                if(vertices!=null&&uv!=null){
                    int q=i*4;

                    float lowX=uv[q].x, highX=lowX, lowY=uv[q].y, highY=lowY;
                    point=Vector3.zero;
                    for(int j=q;j<q+4;j++){
                        var v=vertices[j];var u=uv[j];point+=v*.25f;
                        lowX=Math.Min(lowX,u.x);highX=Math.Max(highX,u.x);lowY=Math.Min(lowY,u.y);highY=Math.Max(highY,u.y);
                    }
                    Vector3 left=Vector3.zero,right=Vector3.zero,top=Vector3.zero,bottom=Vector3.zero;
                    for(int j=q;j<q+4;j++){
                        var v=vertices[j]*.5f;var u=uv[j];
                        if(u.x<(lowX+highX)*.5f)left+=v;else right+=v;
                        if(u.y<(lowY+highY)*.5f)bottom+=v;else top+=v;
                    }
                    size=Vector3.Distance(left,right);sy=Vector3.Distance(bottom,top);
                    angle=Mathf.Atan2(right.y-left.y,right.x-left.x)*Mathf.Rad2Deg;
                }
                if(size<=0||sy<=0||size>100||sy>100)continue;
                float scale=size*sprite.pixelsPerUnit/Math.Max(1f,Math.Max(sprite.rect.width,sprite.rect.height));
                long id=((long)(uint)emitter.GetInstanceID()<<32)|part.m_RandomSeed;
                var state=new RenderState{Id=id,Flip=128,Asset=sprites>0?HudAsset(sprite):AssetId(sprite),X=point.x,Y=point.y,Z=point.z,Sx=vertices==null?scale:size/sprite.bounds.size.x,Sy=vertices==null?scale*sy/size:sy/sprite.bounds.size.y,
                    Angle=angle,Layer=renderer.sortingLayerID,Order=renderer.sortingOrder,Color=Pack(colours!=null&&colours.Length>=n*4?colours[i*4]:emitter.GetParticleCurrentColor(ref part))};
                
                state.Effect=particleEffect.Effect;state.Outline=particleEffect.Outline;state.OutlineWidth=particleEffect.OutlineWidth;
                state.Tint=particleEffect.Tint;state.TintStrength=particleEffect.TintStrength;
                world.Add(new WorldSprite(state,point.x-size,point.y-size,point.x+size,point.y+size,false));
                if(!salvo&&!flame&&--budget==0)break;
            }
        }
    }
    private int AssetId(Sprite sprite,bool queuePixels=true)
    {
        int native=sprite.GetInstanceID();
        if(!_assetIds.TryGetValue(native,out int id))_assetIds[native]=id=_assetIds.Count+1;
        if(queuePixels&&_pixelRequests.Add(id))_assetWork.Enqueue(sprite);
        return id;
    }
    private RenderState SpriteState(SpriteRenderer sprite)
    {
        var t=sprite.transform;var p=t.position;var scale=t.lossyScale;
        var group=sprite.GetComponentInParent<SortingGroup>();
        bool nativeEffect=sprite.sprite.name.StartsWith("VFX_",StringComparison.OrdinalIgnoreCase);
        var state=new RenderState{Id=sprite.GetInstanceID(),Asset=nativeEffect||sprite.sprite.packed||sprite.drawMode!=SpriteDrawMode.Simple||sprite.name=="EnemyRenderer"?HudAsset(sprite.sprite):AssetId(sprite.sprite),X=p.x,Y=p.y,Z=p.z,
            DrawMode=(byte)sprite.drawMode,Width=sprite.size.x,Height=sprite.size.y,
            Sx=scale.x,Sy=scale.y,Angle=t.eulerAngles.z,Layer=group!=null?group.sortingLayerID:sprite.sortingLayerID,
            Order=group!=null?group.sortingOrder+sprite.sortingOrder:sprite.sortingOrder,Color=Pack(sprite.color),Flip=(byte)((sprite.flipX?1:0)|(sprite.flipY?2:0))};
        if(sprite.name=="EnemyRenderer")state.Flip|=16;
        CaptureShader(sprite,ref state,sprite.name=="EnemyRenderer"||nativeEffect);
        if(state.Effect!=0){state.Asset=HudAsset(sprite.sprite);var rot=t.eulerAngles;state.Pitch=rot.x;state.Yaw=rot.y;state.DepthScaleDelta=scale.z-1;}
        return state;
    }
    private readonly Dictionary<int,byte[]> _effectRecipes=new();
    private readonly Dictionary<int,(bool Outline,bool Tint,bool Graph,bool Additive)> _shaderKinds=new();
    private readonly Dictionary<int,HashSet<int>> _sentEffects=new();
    private readonly Dictionary<int,(string Name,string Shader)> _remoteRecipes=new();
    private readonly Dictionary<int,Material?> _remoteMaterials=new();
    private readonly MaterialPropertyBlock _worldProperties=new();
    private Color WorldColor(Material material,int property,Color fallback)=>
        _worldProperties.HasColor(property)?_worldProperties.GetColor(property):material.HasProperty(property)?material.GetColor(property):fallback;
    private float WorldFloat(Material material,int property,float fallback)=>
        _worldProperties.HasFloat(property)?_worldProperties.GetFloat(property):material.HasProperty(property)?material.GetFloat(property):fallback;
    private const string CitadelMistShader="Shader Graphs/S_CitadelOfSkulls_Mist";
    private static readonly int MistIntensity=Shader.PropertyToID("_Intensity"),MistScreen=Shader.PropertyToID("_Screen");
    private static int OutlineColor=>Game::CustomMaterialProps.OUTLINE_COLOR_ID;
    private static int OutlineWidth=>Game::CustomMaterialProps.OUTLINE_WIDTH_ID;
    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void CaptureShader(Renderer sprite,ref RenderState state,bool preserveMaterial=false)
    {
        var mat=sprite.sharedMaterial;
        if(mat==null)return;
        int id=mat.GetInstanceID();
        if(!_shaderKinds.TryGetValue(id,out var kind)){
            var shader=mat.shader;if(shader==null)return;
            string name=shader.name;
            kind=(mat.HasProperty(OutlineWidth),mat.HasProperty(Enemy.ApplyTintFill),name.StartsWith("Shader Graphs/",StringComparison.Ordinal)||name.StartsWith("Custom/",StringComparison.Ordinal),name.IndexOf("Additive",StringComparison.OrdinalIgnoreCase)>=0);
            _shaderKinds[id]=kind;
        }
        preserveMaterial|=kind.Graph;
        if(!preserveMaterial&&!kind.Outline&&!kind.Additive)return;
        sprite.GetPropertyBlock(_worldProperties);
        float width=kind.Outline?WorldFloat(mat,OutlineWidth,0):0;
        float tint=kind.Tint?WorldFloat(mat,Enemy.ApplyTintFill,0):0;
        if(!preserveMaterial&&kind.Outline&&width<=0&&tint<=0)return;
        if(!_effectRecipes.ContainsKey(id)){
            using var b=new MemoryStream();using var w=new BinaryWriter(b);w.Write((byte)19);w.Write(id);w.Write(mat.name);w.Write(mat.shader.name);if(GeneratedHitMaterial(mat.name,mat.shader.name))WriteHitMaterial(w,mat);_effectRecipes[id]=b.ToArray();
        }
        state.Effect=id;state.OutlineWidth=width;state.TintStrength=tint;
        if(!kind.Outline&&!kind.Tint&&mat.shader.name==CitadelMistShader){state.OutlineWidth=WorldFloat(mat,MistIntensity,1);state.TintStrength=WorldFloat(mat,MistScreen,0);}
        state.Outline=kind.Outline?Pack(WorldColor(mat,OutlineColor,Color.clear)):0;state.Tint=kind.Tint?Pack(WorldColor(mat,Enemy.TintFillColor,Color.clear)):0;
    }
    private readonly List<Material> _generatedHitMaterials=new();
    private const string HitShader="Wilson/S_WS_BaseSpriteShader";
    private static bool GeneratedHitMaterial(string name,string shader)=>shader==HitShader&&name.StartsWith("BaseSpriteShader-",StringComparison.Ordinal);
    private static void WriteHitMaterial(BinaryWriter w,Material mat)
    {
        var keywords=mat.shaderKeywords;w.Write(keywords.Length);foreach(string k in keywords)w.Write(k);
        var shader=mat.shader;int count=shader.GetPropertyCount();w.Write(count);
        for(int i=0;i<count;i++){
            string key=shader.GetPropertyName(i);var type=shader.GetPropertyType(i);w.Write(key);
            if(type==UnityEngine.Rendering.ShaderPropertyType.Color||type==UnityEngine.Rendering.ShaderPropertyType.Vector){
                w.Write((byte)(type==UnityEngine.Rendering.ShaderPropertyType.Color?1:2));
                Vector4 v=type==UnityEngine.Rendering.ShaderPropertyType.Color?(Vector4)mat.GetColor(key):mat.GetVector(key);
                w.Write(v.x);w.Write(v.y);w.Write(v.z);w.Write(v.w);
            }else if(type==UnityEngine.Rendering.ShaderPropertyType.Int){w.Write((byte)3);w.Write(mat.GetInteger(key));}
            else if(type==UnityEngine.Rendering.ShaderPropertyType.Texture)w.Write((byte)4);
            else{w.Write((byte)0);w.Write(mat.GetFloat(key));}
        }
    }
    private void ReadHitMaterial(BinaryReader r,int id,string name)
    {
        int count=r.ReadInt32();if(count<0||count>128)throw new InvalidDataException("Hit material keywords");
        var keywords=new string[count];for(int i=0;i<count;i++){keywords[i]=r.ReadString();if(keywords[i].Length>256)throw new InvalidDataException("Hit keyword");}
        count=r.ReadInt32();if(count<0||count>256)throw new InvalidDataException("Hit material properties");
        var shader=Shader.Find(HitShader);Material? mat=null;
        try{
            if(shader!=null&&shader.isSupported&&_generatedHitMaterials.Count<128&&!_remoteMaterials.ContainsKey(id))mat=new Material(shader){name=name,shaderKeywords=keywords};
            for(int i=0;i<count;i++){
                string key=r.ReadString();int kind=r.ReadByte();if(key.Length>256||kind>4)throw new InvalidDataException("Hit material property");
                bool apply=mat!=null&&mat.HasProperty(key);
                if(kind==4)continue;
                if(kind==3){int v=r.ReadInt32();if(apply)mat!.SetInteger(key,v);continue;}
                float Read(){float v=r.ReadSingle();if(!float.IsFinite(v))throw new InvalidDataException("Hit material number");return v;}
                if(kind==0){float v=Read();if(apply)mat!.SetFloat(key,v);continue;}
                var vec=new Vector4(Read(),Read(),Read(),Read());
                if(apply){if(kind==1)mat!.SetColor(key,(Color)vec);else mat!.SetVector(key,vec);}
            }
            if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Hit material size");
            if(mat!=null){_remoteMaterials[id]=mat;_generatedHitMaterials.Add(mat);mat=null;}
        }finally{if(mat!=null)Object.Destroy(mat);}
    }
    private void ApplyShader(SpriteRenderer renderer,RenderState state)
    {
        if(state.Effect==0){if(renderer.sharedMaterial!=_material){renderer.sharedMaterial=_material;renderer.SetPropertyBlock(null);}return;}
        if(!_remoteRecipes.TryGetValue(state.Effect,out var recipe))return;
        bool proceduralOverlay=recipe.Shader==CitadelMistShader||recipe.Shader=="Shader Graphs/Shader_NagashVignette";
        if(!GuestVisualAssets.Ready){if(proceduralOverlay)renderer.enabled=false;return;}
        if(!_remoteMaterials.TryGetValue(state.Effect,out var mat)||mat==null){
            mat=GuestVisualAssets.FindMaterial(recipe.Name,recipe.Shader);_remoteMaterials[state.Effect]=mat;
        }
        if(mat==null){if(proceduralOverlay)renderer.enabled=false;return;}
        renderer.sharedMaterial=mat;_worldProperties.Clear();
        if(recipe.Shader==CitadelMistShader){_worldProperties.SetFloat(MistIntensity,state.OutlineWidth);_worldProperties.SetFloat(MistScreen,state.TintStrength);}
        if(mat.HasProperty(OutlineWidth)){_worldProperties.SetFloat(OutlineWidth,state.OutlineWidth);_worldProperties.SetColor(OutlineColor,Unpack(state.Outline));}
        if(mat.HasProperty(Enemy.ApplyTintFill)){_worldProperties.SetFloat(Enemy.ApplyTintFill,state.TintStrength);_worldProperties.SetColor(Enemy.TintFillColor,Unpack(state.Tint));}
        renderer.SetPropertyBlock(_worldProperties);
    }
    private void ExportAsset(Sprite sprite,bool fallback=false)
    {
        if(sprite==null)return;
        int id=_assetIds[sprite.GetInstanceID()];
        if(!fallback&&_assetPackets.ContainsKey(id))return;
        try
        {
            var source=sprite.texture;var rect=sprite.textureRect;
            int w=Math.Max(1,(int)rect.width),h=Math.Max(1,(int)rect.height);
            if(w>8192||h>8192||(long)w*h>8*1024*1024)throw new InvalidDataException("Sprite is too large for combat replication");
            var rt=RenderTexture.GetTemporary(w,h,0,RenderTextureFormat.ARGB32);
            var previous=RenderTexture.active;Texture2D? copy=null;
            try
            {
                Graphics.Blit(source,rt,new Vector2(rect.width/source.width,rect.height/source.height),new Vector2(rect.x/source.width,rect.y/source.height));
                RenderTexture.active=rt;copy=new Texture2D(w,h,TextureFormat.RGBA32,false);
                copy.ReadPixels(new Rect(0,0,w,h),0,0,false);copy.Apply(false,false);
                byte[] png=ImageConversion.EncodeToPNG(copy).ToArray();
                var pivot=sprite.pivot-sprite.textureRectOffset;
                var border=sprite.border;
                (fallback?_fallbackPackets:_assetPackets)[id]=CombatWire.Asset(id,sprite.pixelsPerUnit,pivot.x/w,pivot.y/h,png,border.x,border.y,border.z,border.w,(byte)source.filterMode);
            }
            finally{RenderTexture.active=previous;RenderTexture.ReleaseTemporary(rt);if(copy!=null)Object.Destroy(copy);}
        }
        catch(Exception e){Plugin.Logger.LogWarning("Sprite replication "+sprite.name+": "+e.Message);}
    }
    private void UpdateMapTile(RenderState state)
    {
        if(_tiles.TryGetValue(state.Id,out var previous)&&previous.Equals(state))return;
        _tiles[state.Id]=state;
        if(state.Asset==0)_retiredTiles.Add(state.Id);else _retiredTiles.Remove(state.Id);
        foreach(var pending in _pendingMapChanges.Values)pending.Add(state.Id);
    }
    private void SendMapChanges(int peer)
    {
        if(!_pendingMapChanges.TryGetValue(peer,out var pending))
            _pendingMapChanges[peer]=pending=new HashSet<long>(_tiles.Keys);
        if(pending.Count==0)return;
        _queuedTiles.Clear();
        var batch=new List<RenderState>(Math.Min(256,pending.Count));
        foreach(long id in pending){
            if(!_tiles.TryGetValue(id,out var tile)){_queuedTiles.Add(id);continue;}
            if(tile.Asset!=0&&!_assetPackets.ContainsKey(tile.Asset))continue;
            batch.Add(tile);_queuedTiles.Add(id);
            if(batch.Count==256){_channel!.Send(peer,CombatWire.Map(_scene,batch));batch.Clear();}
        }
        if(batch.Count!=0)_channel!.Send(peer,CombatWire.Map(_scene,batch));
        foreach(long id in _queuedTiles)pending.Remove(id);
    }
    private void ScanMap(int budget)
    {
        if(_mapDone)return;
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        for(int i=0;i<budget&&!_mapDone;i++)
        {
            var region=_mapRegions[_tilemapIndex];var map=region.Map;
            var bounds=region.Bounds;var cell=new Vector3Int(_tileX,_tileY,0);
            var sprite=map!=null&&map.gameObject.activeInHierarchy?map.GetSprite(cell):null;
            if(map==null){_mapDone=true;_nextMapScan=Time.unscaledTime;break;}
            var p=map.GetCellCenterWorld(cell)+(region.Origin-map.transform.position)+region.Offset;
            var key=(region.Id,Mathf.RoundToInt(p.x*1024),Mathf.RoundToInt(p.y*1024),0,0);
            if(sprite!=null)
            {
                _scannedTileKeys.Add(key);
                var m=map.GetTransformMatrix(cell);var scale=Vector3.Scale(region.Scale,m.lossyScale);
                if(!_tileKeys.TryGetValue(key,out long id))_tileKeys[key]=id=_tileId--;
                UpdateMapTile(new RenderState{Id=id,Asset=HudAsset(sprite),X=p.x+map.transform.TransformVector(m.GetColumn(3)).x,Y=p.y+map.transform.TransformVector(m.GetColumn(3)).y,Z=p.z,Sx=scale.x,Sy=scale.y,Angle=map.transform.eulerAngles.z+m.rotation.eulerAngles.z,
                    Layer=region.Layer,Order=region.Order,Color=Pack(region.Color*map.GetColor(cell))});
            }
            else if(_tileKeys.TryGetValue(key,out long removed)&&_tiles.TryGetValue(removed,out var old)&&old.Asset!=0)
                UpdateMapTile(new RenderState{Id=removed,Asset=0});
            if(++_tileX>=bounds.xMax){_tileX=bounds.xMin;_tileY++;}
            if(_tileY>=bounds.yMax)
            {
                if(++_tilemapIndex>=_mapRegions.Count)
                {
                    _mapDone=true;_nextMapScan=Time.unscaledTime+.25f;
                    // Remove old virtual regions after the whole scan, including
                    // when the host's native pool moves or players separate.
                    foreach(var stale in _tileKeys.Keys.Where(k=>!_scannedTileKeys.Contains(k)).ToArray())
                    {long id=_tileKeys[stale];UpdateMapTile(new RenderState{Id=id,Asset=0});_tileKeys.Remove(stale);}
                }
                else{_tileX=_mapRegions[_tilemapIndex].Bounds.xMin;_tileY=_mapRegions[_tilemapIndex].Bounds.yMin;}
            }
            if((i&15)==15&&(System.Diagnostics.Stopwatch.GetTimestamp()-started)/(double)System.Diagnostics.Stopwatch.Frequency>=.002)break;
        }
    }
    private void Receive(byte[] bytes)
    {
        using var r=new BinaryReader(new MemoryStream(bytes,false));byte kind=r.ReadByte();
        if(kind==24){int id=r.ReadInt32();string key=r.ReadString();if(id==0||key.Length>512||r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Particle template");_emitterKeys[id]=key;return;}
        if(kind==23){ReadBattleAudio(r);return;}
        if(kind==22){ReceiveFeedback(r);return;}
        if(kind==20){
            _channel!.ReadPickOffer(r);
            if(_channel.PickRound>0){
                if(_viewActive||_frame!=null)Receive(CombatWire.End(_scene));
                _channel.ReturnToLobby=false;
            }
            return;
        }
        if(kind==19){int id=r.ReadInt32();string name=r.ReadString(),shader=r.ReadString();if(id==0||name.Length>512||shader.Length>512)throw new InvalidDataException("World effect");if(GeneratedHitMaterial(name,shader))ReadHitMaterial(r,id,name);else if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("World effect size");_remoteRecipes[id]=(name,shader);return;}
        if(kind==17){int n=r.ReadByte();if(n>200||bytes.Length!=2+2*n)throw new InvalidDataException("Invalid host roster");var ids=new int[n];for(int i=0;i<n;i++){ids[i]=r.ReadUInt16();if(ids[i]<5000||ids[i]>=5200)throw new InvalidDataException("Invalid hero");}_channel!.HostRoster=ids;return;}
        if(kind==7)
        {
            if(bytes.Length!=9)throw new InvalidDataException("Invalid run-end packet");
            long ended=r.ReadInt64();_endedScene=Math.Max(_endedScene,ended);
            if(_scene>ended||(_channel!.PickRound>0&&!_viewActive))return;
            foreach(var obj in _remoteObjects.Values)if(obj!=null)Object.Destroy(obj.gameObject);
            _remoteObjects.Clear();_targets.Clear();_displayOrigins.Clear();_enemySteps.Clear();_staticIds.Clear();_pendingTiles.Clear();_waitingSprites.Clear();_frame=null;_choices.Reset();RestoreView();
            _hud.Hide();_revivalOverlay.Clear();_channel!.ReturnToLobby=true;
            _status="Run ended. Waiting for host's next run.";return;
        }
        if(kind==5){_choices.Receive(r);_hud.DismissEarlierChoice(_choices.Token);return;}
        if(kind==8){var hud=HudWire.Read(r);if(hud.Scene>_endedScene&&hud.Scene>=_scene&&(hud.Owner<0||hud.Results||hud.ChoiceToken>=_choices.Token))_hud.Apply(hud,_remoteAssets,HudAction);return;}
        if(kind==11){_choices.Acknowledge(r);return;}
        if(kind==15)
        {
            var reference=HudSpriteReference.Read(r);int id=reference.Id;
            if(reference.Name.StartsWith(GuestSpriteLibrary.FlamePrefix,StringComparison.Ordinal)&&_flameAssets.Add(id))_pendingFlameSamplers.Enqueue(id);
            if(_remoteAssets.ContainsKey(id))return;
            var rect=new Rect(reference.X,reference.Y,reference.Width,reference.Height);
            var sprite=_spriteLibrary.Resolve(reference.Name,reference.Atlas,rect,new Vector2(reference.PivotX,reference.PivotY),reference.PixelsPerUnit,out bool wrapper);
            if(sprite!=null){_remoteAssets[id]=sprite;if(wrapper){sprite.hideFlags=HideFlags.DontUnloadUnusedAsset;_borrowedTextures.Add(id);}else _borrowedSprites.Add(id);ApplyPendingAsset(id);}
            else{var message=new byte[5];message[0]=16;BitConverter.GetBytes(id).CopyTo(message,1);_channel!.Send(0,message);}
            return;
        }
        if(kind==2)
        {
            int id=r.ReadInt32();float ppu=r.ReadSingle(),px=r.ReadSingle(),py=r.ReadSingle();
            var border=new Vector4(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());byte filter=r.ReadByte();if(filter>2)throw new InvalidDataException("Invalid texture filter");int size=r.ReadInt32();
            if(!float.IsFinite(border.x)||!float.IsFinite(border.y)||!float.IsFinite(border.z)||!float.IsFinite(border.w)||border.x<0||border.y<0||border.z<0||border.w<0||border.x>16384||border.y>16384||border.z>16384||border.w>16384)throw new InvalidDataException("Invalid sprite border");
            if(id<1||id>100000||!float.IsFinite(ppu)||ppu<=0||ppu>100000||!float.IsFinite(px)||!float.IsFinite(py)||Math.Abs(px)>10000||Math.Abs(py)>10000||size<1||size>4*1024*1024||size!=bytes.Length-r.BaseStream.Position)throw new InvalidDataException($"Invalid sprite asset {id}: ppu={ppu}, pivot={px},{py}, bytes={size}");
            if(_remoteAssets.ContainsKey(id))return;
            var texture=BannerLoader.LoadBytes(r.ReadBytes(size));
            texture.filterMode=(FilterMode)filter;texture.hideFlags=HideFlags.DontUnloadUnusedAsset;texture.wrapMode=TextureWrapMode.Clamp;
            _remoteAssets[id]=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),new Vector2(px,py),ppu,0,SpriteMeshType.FullRect,border);
            _remoteAssets[id].hideFlags=HideFlags.DontUnloadUnusedAsset;
            if(_flameAssets.Contains(id))_pendingFlameSamplers.Enqueue(id);
            ApplyPendingAsset(id);
            return;
        }
        if(kind==3)
        {
            _receivedFrames++;
            var frame=CombatWire.ReadFrame(r);if(frame.Scene<=_endedScene||frame.Scene<_scene||(_frame!=null&&frame.Scene==_frame.Scene&&frame.Tick<=_frame.Tick))return;
            bool continuous=_frame!=null&&_frame.Scene==frame.Scene;
            SetScene(frame.Scene);EnableView(frame.Ortho);
            float interval=Time.unscaledTime-_lastWorldAt;
            if(continuous&&interval>0)_visualInterval=Mathf.Clamp(Mathf.Lerp(_visualInterval,interval,.2f),.025f,.14f);
            var me=frame.Players.Find(p=>p.Slot==_channel!.LocalSlot);
            var prior=continuous?_frame!.Players.Find(p=>p.Slot==_channel!.LocalSlot):me;
            _cameraStep=new Vector3(me.X-prior.X,me.Y-prior.Y,0);
            if(_cameraStep.sqrMagnitude>.09f||!frame.Phase.EndsWith("Playing",StringComparison.Ordinal))_cameraStep=Vector3.zero;
            _frame=frame;_lastWorldAt=Time.unscaledTime;
            var live=new HashSet<long>();
            _waitingSprites.Clear();
            ApplyGroundWarnings(frame);
            ApplyEmitters(frame);_visibleFlames.Clear();
            foreach(var state in frame.Sprites){
                if(state.DrawMode==5){DrawFlameMesh(state);continue;}
                if(state.DrawMode==3||((state.Flip&128)!=0&&_nativeParticleSources.Contains((uint)(state.Id>>32))))continue;
                live.Add(state.Id);Apply(state,false);
            }
            foreach(long id in _flameMeshes.Keys.Where(id=>!_visibleFlames.Contains(id)).ToArray())RemoveFlame(id);
            foreach(long stale in _targets.Keys.Where(k=>!live.Contains(k)).ToArray())
            {RecycleRenderer(stale);_remoteObjects.Remove(stale);_targets.Remove(stale);_displayOrigins.Remove(stale);_enemySteps.Remove(stale);ForgetDigit(stale);}
            _status="Connected to host";return;
        }
        if(kind==4){long scene=r.ReadInt64();if(scene<=_endedScene||scene<_scene)return;SetScene(scene);foreach(var state in CombatWire.ReadSprites(r))Apply(state,true);return;}
        throw new InvalidDataException("Unexpected combat packet kind");
    }
    private void SetScene(long scene)
    {
        if(_scene==scene)return;ClearEmitters();_scene=scene;_cameraVelocity=Vector3.zero;_cameraStep=Vector3.zero;ClearDigitMeshes();
        foreach(var obj in _remoteObjects.Values)if(obj!=null)Object.Destroy(obj.gameObject);
        _remoteObjects.Clear();_targets.Clear();_displayOrigins.Clear();_enemySteps.Clear();_staticIds.Clear();_pendingTiles.Clear();_waitingSprites.Clear();
    }
    private void EnableView(float ortho)
    {
        if(_camera==null)
        {
            var obj=new GameObject("Coop-Independent-Camera");Object.DontDestroyOnLoad(obj);
            _camera=obj.AddComponent<Camera>();_camera.orthographic=true;_camera.depth=100;
            _camera.cullingMask=1<<30;_camera.clearFlags=CameraClearFlags.SolidColor;_camera.backgroundColor=new Color(.06f,.06f,.06f);
            _camera.transform.position=new Vector3(0,0,-10);
            var shader=Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");if(shader==null)shader=Shader.Find("Sprites/Default");
            if(shader!=null)_material=new Material(shader);
        }
        _camera.orthographicSize=ortho;_camera.enabled=true;
        if(_viewActive)return;_viewActive=true;
        foreach(var canvas in Object.FindObjectsOfType<Canvas>())if(canvas.enabled&&(_hud.Canvas==null||canvas.Pointer!=_hud.Canvas.Pointer)){_hiddenCanvases.Add(canvas);canvas.enabled=false;}
        foreach(var camera in Object.FindObjectsOfType<Camera>())if(camera.Pointer!=_camera.Pointer&&camera.enabled){_hiddenCameras.Add(camera);camera.enabled=false;}
    }
    private void RestoreView()
    {
        ClearEmitters();
        while(_particlePool.Count>0){var item=_particlePool.Pop();if(item!=null)Object.Destroy(item.gameObject);}
        ResetFeedback();
        foreach(var canvas in _hiddenCanvases)if(canvas!=null)canvas.enabled=true;
        foreach(var camera in _hiddenCameras)if(camera!=null)camera.enabled=true;
        _hiddenCanvases.Clear();_hiddenCameras.Clear();if(_camera!=null)_camera.enabled=false;_viewActive=false;
    }
    private readonly Stack<SpriteRenderer> _particlePool=new();
    private void RecycleRenderer(long id){
        var renderer=_remoteObjects[id];
        if((_targets[id].Flip&128)!=0&&_particlePool.Count<256){renderer.enabled=false;renderer.sprite=null;_particlePool.Push(renderer);}
        else Object.Destroy(renderer.gameObject);
    }
    private void Apply(RenderState state,bool tile)
    {
        if(tile)_pendingTiles.Remove(state.Id);
        if(tile&&state.Asset==0)
        {
            if(_remoteObjects.TryGetValue(state.Id,out var deleted)){Object.Destroy(deleted.gameObject);_remoteObjects.Remove(state.Id);}
            _targets.Remove(state.Id);_staticIds.Remove(state.Id);return;
        }
        if(!_remoteAssets.TryGetValue(state.Asset,out var sprite)){if(tile)_pendingTiles[state.Id]=state;
            else{
                if(!_waitingSprites.TryGetValue(state.Asset,out var waiting))_waitingSprites[state.Asset]=waiting=new List<RenderState>();
                waiting.Add(state);
            }
            return;}
        if(!tile&&(state.Flip&112)==0&&state.Effect==0&&_targets.TryGetValue(state.Id,out var previous)&&previous.Equals(state)&&_remoteObjects.TryGetValue(state.Id,out var unchanged)){
            _displayOrigins[state.Id]=unchanged.transform.position;
            return;
        }
        if(!_remoteObjects.TryGetValue(state.Id,out var renderer))
        {
            if(!tile&&(state.Flip&128)!=0&&_particlePool.Count>0)renderer=_particlePool.Pop();
            else{
                var obj=new GameObject("Coop-Entity-"+state.Id);obj.layer=30;Object.DontDestroyOnLoad(obj);
                renderer=obj.AddComponent<SpriteRenderer>();
            }
            if(_material!=null)renderer.sharedMaterial=_material;
            renderer.SetPropertyBlock(null);
            _remoteObjects[state.Id]=renderer;renderer.transform.position=new Vector3(state.X,state.Y,state.Z);
        }
        renderer.enabled=true;
        
        renderer.sprite=sprite;if(!tile)ApplyShader(renderer,state);renderer.color=Unpack(state.Color);renderer.flipX=(state.Flip&1)!=0;renderer.flipY=(state.Flip&2)!=0;
        renderer.drawMode=(SpriteDrawMode)state.DrawMode;if(state.DrawMode!=0)renderer.size=new Vector2(state.Width,state.Height);
        if((state.Flip&32)!=0)ApplyDigitColours(renderer,sprite,state);
        renderer.sortingLayerID=state.Layer;renderer.sortingOrder=state.Order;
        renderer.transform.localScale=new Vector3(state.Sx,state.Sy,1+state.DepthScaleDelta);renderer.transform.rotation=Quaternion.Euler(state.Pitch,state.Yaw,state.Angle);
        if(tile){_staticIds.Add(state.Id);renderer.transform.position=new Vector3(state.X,state.Y,state.Z);}else
        {
            var target=new Vector3(state.X,state.Y,state.Z);
            var current=renderer.transform.position;
            if((target-current).sqrMagnitude>4){current=target;renderer.transform.position=target;}
            if((state.Flip&80)!=0&&_targets.TryGetValue(state.Id,out var last)){
                var step=target-new Vector3(last.X,last.Y,last.Z);
                _enemySteps[state.Id]=step.sqrMagnitude<.09f?step:Vector3.zero;
            }
            _displayOrigins[state.Id]=current;_targets[state.Id]=state;
        }
    }
    public void OnGUI()
    {

    }
    private static uint Pack(Color c)
    {var x=(Color32)c;return(uint)(x.r|(x.g<<8)|(x.b<<16)|(x.a<<24));}
    private static Color Unpack(uint c)=>new Color32((byte)c,(byte)(c>>8),(byte)(c>>16),(byte)(c>>24));
    public void OnDestroy(){Stop();}
}













