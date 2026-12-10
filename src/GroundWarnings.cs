extern alias Game;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object=UnityEngine.Object;
using Zone=Game::Wilson.Objects.WarningZone;

namespace WarhammerCoop;
public sealed partial class GameplayRuntime
{
    private readonly Dictionary<int,Zone> _groundZones=new();
    private float _nextZoneScan,_nextZoneTemplateScan;
    private readonly Dictionary<byte,MeshRenderer> _zoneTemplates=new();
    private readonly Dictionary<int,MeshRenderer> _zoneCopies=new();
    private static MeshRenderer ZoneMesh(Zone zone,byte shape)=>shape switch{
        0=>zone.rectGroundWarningMesh,1=>zone.circleGroundWarningMesh,_=>zone.directionalGroundWarningMesh
    };
    private static void TrackGroundWarning(Zone __instance){
        var rt=Instance;if(rt?.SendingCombat==true&&__instance!=null)rt._groundZones[__instance.GetInstanceID()]=__instance;
    }
    private void CaptureGroundWarnings(CombatFrame frame)
    {
        if(Time.unscaledTime>=_nextZoneScan){
            foreach(var id in _groundZones.Where(p=>p.Value==null||!p.Value.gameObject.activeInHierarchy).Select(p=>p.Key).ToArray())_groundZones.Remove(id);
            foreach(var z in Object.FindObjectsByType<Zone>(FindObjectsSortMode.None))_groundZones[z.GetInstanceID()]=z;
            _nextZoneScan=Time.unscaledTime+2;
        }
        foreach(var zone in _groundZones.Values){
            if(zone==null||!zone.gameObject.activeInHierarchy)continue;
            for(byte shape=0;shape<3;shape++){
                var r=ZoneMesh(zone,shape);
                if(r==null||!r.enabled||r.forceRenderingOff||!r.gameObject.activeInHierarchy||r.sharedMaterial==null||frame.Warnings.Count>=1024)continue;
                var m=r.sharedMaterial;var t=r.transform;var p=t.position;var a=t.eulerAngles;var s=t.lossyScale;
                r.GetPropertyBlock(_worldProperties);
                var color=WorldColor(m,Zone._EnemyWarningZoneColorID,zone.globalWarningZoneColor);
                float alpha=WorldFloat(m,Zone._WarningZoneAlphaID,1);
                float length=WorldFloat(m,Zone._DirectionalZoneLengthID,0);
                frame.Warnings.Add(new GroundWarning(r.GetInstanceID(),shape,p.x,p.y,p.z,a.x,a.y,a.z,s.x,s.y,s.z,Pack(color),alpha,length,r.sortingLayerID,r.sortingOrder));
            }
        }
    }
    private void ApplyGroundWarnings(CombatFrame frame)
    {
        if(frame.Warnings.Count==0&&_zoneCopies.Count==0)return;
        if(!GuestVisualAssets.Ready)return;
        var live=new HashSet<int>();
        foreach(var z in frame.Warnings){
            if(!_zoneCopies.TryGetValue(z.Id,out var r)||r==null){
                if((!_zoneTemplates.TryGetValue(z.Shape,out var template)||template==null)&&Time.unscaledTime>=_nextZoneTemplateScan){
                    _nextZoneTemplateScan=Time.unscaledTime+2;
                    foreach(var zone in Resources.FindObjectsOfTypeAll<Zone>()){
                        if(zone==null)continue;
                        for(byte i=0;i<3;i++){var candidate=ZoneMesh(zone,i);if(candidate!=null&&candidate.sharedMaterial!=null&&candidate.GetComponent<MeshFilter>()?.sharedMesh!=null)_zoneTemplates[i]=candidate;}
                        if(_zoneTemplates.Count==3)break;
                    }
                }
                if(!_zoneTemplates.TryGetValue(z.Shape,out template)||template==null)continue;
                var go=new GameObject("Coop-GroundWarning");go.layer=30;Object.DontDestroyOnLoad(go);
                go.AddComponent<MeshFilter>().sharedMesh=template.GetComponent<MeshFilter>().sharedMesh;
                r=go.AddComponent<MeshRenderer>();r.sharedMaterial=template.sharedMaterial;_zoneCopies[z.Id]=r;
            }
            live.Add(z.Id);var t=r.transform;t.SetPositionAndRotation(new Vector3(z.X,z.Y,z.Z),Quaternion.Euler(z.Rx,z.Ry,z.Rz));t.localScale=new Vector3(z.Sx,z.Sy,z.Sz);
            r.sortingLayerID=z.Layer;r.sortingOrder=z.Order;
            _worldProperties.Clear();_worldProperties.SetColor(Zone._EnemyWarningZoneColorID,Unpack(z.Color));_worldProperties.SetFloat(Zone._WarningZoneAlphaID,z.Alpha);
            if(z.Shape==2)_worldProperties.SetFloat(Zone._DirectionalZoneLengthID,z.Length);
            r.SetPropertyBlock(_worldProperties);
        }
        foreach(int id in _zoneCopies.Keys.Where(id=>!live.Contains(id)).ToArray()){var r=_zoneCopies[id];if(r!=null)Object.Destroy(r.gameObject);_zoneCopies.Remove(id);}
    }
    private void ClearGroundWarnings(){
        foreach(var r in _zoneCopies.Values)if(r!=null)Object.Destroy(r.gameObject);
        _zoneCopies.Clear();_zoneTemplates.Clear();_groundZones.Clear();_nextZoneScan=_nextZoneTemplateScan=0;
    }
}
