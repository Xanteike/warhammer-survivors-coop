using System;
using System.IO;
using HarmonyLib;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace WarhammerCoop;
public sealed partial class GameplayRuntime
{
    private readonly Dictionary<int,(AudioSource Source,AudioClip Clip,float Volume,float Pitch,float At)> _startedVoices=new();
    private static void VoiceStarted(DarkTonic.MasterAudio.SoundGroupVariation __instance)
    {
        var runtime=Instance;if(runtime?.SendingCombat!=true)return;
        var source=__instance.VarAudio;if(source==null||source.clip==null)return;
        runtime._startedVoices[source.GetInstanceID()]=(source,source.clip,source.volume,source.pitch,Time.unscaledTime);
    }
    private AudioSource[] _nativeAudio=Array.Empty<AudioSource>();
    private float _nextAudioScan,_nextAudioSync;
    private readonly Dictionary<int,(int Clip,float At,bool Loop)> _voices=new();
    private readonly Dictionary<int,AudioSource> _guestVoices=new();
    private readonly Dictionary<(string,int,int),AudioClip> _audioClips=new();
    private readonly Dictionary<string,AudioMixerGroup> _mixGroups=new();
    private readonly Dictionary<int,long> _audioPeers=new();
    private readonly HashSet<int> _activeVoices=new();
    private GameObject? _audioRoot;
    private float _nextClipScan;
    private readonly Dictionary<string,AsyncOperationHandle<AudioClip>> _loads=new();
    private readonly Dictionary<int,(string Name,int Samples,int Hz,string Group,bool Loop,float At,float Volume,float Pitch,float Since)> _pendingAudio=new();
    private HashSet<string>? _installedSounds;
    private void CaptureAudio(int[] peers)
    {
        float now=Time.unscaledTime;
        if(now>=_nextAudioScan){
            _nextAudioScan=now+.2f;
            _nativeAudio=UnityEngine.Object.FindObjectsOfType<AudioSource>().ToArray();
        }
        bool sync=now>=_nextAudioSync;if(sync)_nextAudioSync=now+1;
        var fresh=peers.Where(p=>!_audioPeers.TryGetValue(p,out var g)||g!=_channel!.Generation(p)).ToArray();
        var outgoing=peers.ToDictionary(p=>p,p=>new List<byte[]>());
        _activeVoices.Clear();
        var sources=_startedVoices.Count==0?_nativeAudio.AsEnumerable():_nativeAudio.Concat(_startedVoices.Values.Select(v=>v.Source)).Distinct();
        foreach(var source in sources){
            if(source==null)continue;
            bool began=_startedVoices.TryGetValue(source.GetInstanceID(),out var onset);
            if(!began&&(!source.isPlaying||source.clip==null))continue;
            var clip=began?onset.Clip:source.clip;if(clip==null)continue;int id=source.GetInstanceID(),native=clip.GetInstanceID();float at=began?0:source.time;
            bool loop=source.loop,longVoice=loop||clip.length>6;
            bool start=began||!_voices.TryGetValue(id,out var previous)||native!=previous.Clip||(!loop&&at+.04f<previous.At);
            _voices[id]=(native,at,longVoice);_activeVoices.Add(id);
            if(!start&&!(longVoice&&(sync||fresh.Length>0)))continue;
            string name=clip.name,group=source.outputAudioMixerGroup!=null?source.outputAudioMixerGroup.name:"";
            if(name.Length>512||group.Length>512)continue;
            using var b=new MemoryStream();using var w=new BinaryWriter(b);
            w.Write((byte)23);w.Write(_scene);w.Write(id);w.Write(true);w.Write(name);w.Write(clip.samples);w.Write(clip.frequency);w.Write(group);
            w.Write(loop);w.Write(at);w.Write(began?onset.Volume:source.volume);w.Write(began?onset.Pitch:source.pitch);w.Write(start);
            var bytes=b.ToArray();foreach(var peer in start||sync?peers:fresh)outgoing[peer].Add(bytes);
        }
        _startedVoices.Clear();
        foreach(int id in _voices.Keys.Where(v=>!_activeVoices.Contains(v)).ToArray()){
            bool stop=_voices[id].Loop;_voices.Remove(id);if(!stop)continue;
            using var b=new MemoryStream();using var w=new BinaryWriter(b);w.Write((byte)23);w.Write(_scene);w.Write(id);w.Write(false);
            var bytes=b.ToArray();foreach(var peer in peers)outgoing[peer].Add(bytes);
        }
        foreach(var entry in outgoing){
            if(entry.Value.Count==0)continue;
            for(int offset=0;offset<entry.Value.Count;offset+=64){
                int n=Math.Min(64,entry.Value.Count-offset);
                using var buffer=new MemoryStream();using var writer=new BinaryWriter(buffer);
                writer.Write((byte)23);writer.Write((byte)n);
                for(int i=0;i<n;i++){var record=entry.Value[offset+i];writer.Write((ushort)(record.Length-1));writer.Write(record,1,record.Length-1);}
                _channel!.Send(entry.Key,buffer.ToArray());
            }
        }
        foreach(int peer in fresh)_audioPeers[peer]=_channel!.Generation(peer);
    }
    private void ReadBattleAudio(BinaryReader packet)
    {
        int count=packet.ReadByte();if(count>64)throw new InvalidDataException("Invalid audio batch");
        for(int i=0;i<count;i++){
            int length=packet.ReadUInt16();if(length<13||length>4200||length>packet.BaseStream.Length-packet.BaseStream.Position)throw new InvalidDataException("Invalid audio record");
            using var record=new BinaryReader(new MemoryStream(packet.ReadBytes(length),false));ReadVoice(record);
        }
    }
    private void ReadVoice(BinaryReader r)
    {
        long scene=r.ReadInt64();if(scene<=_endedScene||scene<_scene)return;
        int id=r.ReadInt32();if(!r.ReadBoolean()){_pendingAudio.Remove(id);if(_guestVoices.TryGetValue(id,out var stopped))stopped.Stop();return;}
        string name=r.ReadString();int samples=r.ReadInt32(),hz=r.ReadInt32();string group=r.ReadString();
        bool loop=r.ReadBoolean();float at=r.ReadSingle(),volume=r.ReadSingle(),pitch=r.ReadSingle();bool restart=r.ReadBoolean();
        if(name.Length>512||group.Length>512||samples<=0||hz<=0||!float.IsFinite(at)||!float.IsFinite(volume)||!float.IsFinite(pitch))throw new InvalidDataException("Invalid audio event");
        _pendingAudio.Remove(id);
        var key=(name,samples,hz);
        if(!_audioClips.ContainsKey(key)&&Time.unscaledTime>=_nextClipScan){
            _nextClipScan=Time.unscaledTime+5;
            foreach(var c in Resources.FindObjectsOfTypeAll<AudioClip>())if(c!=null)_audioClips[(c.name,c.samples,c.frequency)]=c;
            foreach(var m in Resources.FindObjectsOfTypeAll<AudioMixerGroup>())if(m!=null)_mixGroups[m.name]=m;
        }
        if(!_audioClips.TryGetValue(key,out var clip)||clip==null){
            _installedSounds??=Directory.EnumerateFiles(Path.Combine(Application.streamingAssetsPath,"aa","StandaloneWindows64"),"audio_assets_*.bundle")
                .Select(p=>Path.GetFileNameWithoutExtension(p).Substring("audio_assets_".Length)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if(!_installedSounds.Contains(name))return;
            if(!_loads.ContainsKey(name))_loads[name]=Addressables.LoadAssetAsync<AudioClip>((Il2CppSystem.String)name);
            if(_pendingAudio.Count<128||_pendingAudio.ContainsKey(id))_pendingAudio[id]=(name,samples,hz,group,loop,at,volume,pitch,Time.unscaledTime);
            return;
        }
        PlayVoice(id,clip,group,loop,at,volume,pitch,restart);
    }
    private void PollAudio()
    {
        if(_pendingAudio.Count==0)return;
        foreach(var entry in _pendingAudio.ToArray()){
            var v=entry.Value;var load=_loads[v.Name];if(!load.IsDone)continue;
            _pendingAudio.Remove(entry.Key);if(load.Status!=AsyncOperationStatus.Succeeded)continue;
            var clip=load.Result;if(clip==null||clip.samples!=v.Samples||clip.frequency!=v.Hz)continue;
            _audioClips[(v.Name,v.Samples,v.Hz)]=clip;float elapsed=Time.unscaledTime-v.Since;
            if(!v.Loop&&clip.length<1&&elapsed<.2f)elapsed=0;
            if(!v.Loop&&v.At+elapsed>=clip.length)continue;
            PlayVoice(entry.Key,clip,v.Group,v.Loop,(v.At+elapsed)%clip.length,v.Volume,v.Pitch,true);
        }
    }
    private void PlayVoice(int id,AudioClip clip,string group,bool loop,float at,float volume,float pitch,bool restart)
    {
        if(_audioRoot==null){_audioRoot=new GameObject("Coop-Battle-Audio");UnityEngine.Object.DontDestroyOnLoad(_audioRoot);}
        if(!_guestVoices.TryGetValue(id,out var voice)){
            if(_guestVoices.Count>=128){var idle=_guestVoices.FirstOrDefault(k=>!k.Value.isPlaying);if(idle.Value==null)return;_guestVoices.Remove(idle.Key);voice=idle.Value;}
            else voice=_audioRoot.AddComponent<AudioSource>();_guestVoices[id]=voice;
        }
        voice.spatialBlend=0;voice.loop=loop;voice.pitch=Mathf.Clamp(pitch,-3,3);voice.volume=Mathf.Clamp01(volume);
        voice.outputAudioMixerGroup=_mixGroups.TryGetValue(group,out var mix)?mix:null;
        if(!restart&&voice.isPlaying&&voice.clip==clip)return;
        voice.Stop();voice.clip=clip;voice.time=Mathf.Clamp(at,0,Math.Max(0,clip.length-.02f));voice.Play();
    }
    private void ClearBattleAudio()
    {
        if(_audioRoot!=null)UnityEngine.Object.Destroy(_audioRoot);
        foreach(var h in _loads.Values)if(h.IsValid())Addressables.Release(h);
        _loads.Clear();_pendingAudio.Clear();
        _audioRoot=null;_startedVoices.Clear();_voices.Clear();_guestVoices.Clear();_audioClips.Clear();_mixGroups.Clear();_audioPeers.Clear();
        _nextClipScan=_nextAudioScan=_nextAudioSync=0;_nativeAudio=Array.Empty<AudioSource>();
    }
}
