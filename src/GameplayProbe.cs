extern alias Game;
using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Tilemaps;
using GM=Game::VampireSurvivors.Framework.GameManager;

namespace WarhammerCoop;
public sealed class GameplayProbe:MonoBehaviour
{
    private float _next;
    private IntPtr _last;
    public GameplayProbe(IntPtr p):base(p){}
    public void Update()
    {
        if(Time.unscaledTime<_next)return;_next=Time.unscaledTime+2;
        try{
            foreach(var gm in Resources.FindObjectsOfTypeAll<GM>()){
                if(!gm.gameObject.activeInHierarchy || gm.Player==null || gm.Pointer==_last)continue;
                _last=gm.Pointer;var b=new StringBuilder();
                b.AppendLine("SCENE "+gm.gameObject.scene.name+" players="+gm.PlayerCount+" all="+gm.AllPlayers.Count);
                b.AppendLine("Hero "+gm.Player.gameObject.name+" pos="+gm.Player.transform.position+" move="+gm.Player.PMoveSpeed()+" pixelspeed="+GM.PlayerPxSpeed);
                var sprites=UnityEngine.Object.FindObjectsOfType<SpriteRenderer>();
                b.AppendLine("SPRITES "+sprites.Length);
                foreach(var group in sprites.GroupBy(x=>x.gameObject.name).OrderByDescending(g=>g.Count()).Take(30))b.AppendLine(group.Key+" "+group.Count());
                foreach(var tiles in UnityEngine.Object.FindObjectsOfType<Tilemap>())b.AppendLine("TILEMAP "+tiles.name+" "+tiles.cellBounds+" used="+tiles.GetUsedTilesCount());
                foreach(var camera in UnityEngine.Object.FindObjectsOfType<Camera>())b.AppendLine("CAMERA "+camera.name+" ortho="+camera.orthographicSize+" pos="+camera.transform.position);
                File.WriteAllText(Path.Combine(Plugin.ModRoot,"gameplay-probe.txt"),b.ToString());Plugin.Logger.LogInfo("Gameplay runtime captured.");
            }
        }catch(Exception e){Plugin.Logger.LogError("Gameplay probe: "+e.Message);}
    }
}
