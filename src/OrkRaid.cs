extern alias Game;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using GM=Game::VampireSurvivors.Framework.GameManager;
using Enemy=Game::VampireSurvivors.Objects.Characters.EnemyController;
using EnemyType=Game::VampireSurvivors.Data.EnemyType;

namespace WarhammerCoop;
// Additional host-owned encounters. Native enemy AI, damage, rewards and pooling remain in use.
internal sealed class OrkRaid
{
    private readonly Dictionary<IntPtr,Raider> _alive=new();
    private Sprite[][]? _frames;
    private GM? _game;
    private float _nextWave;
    private int _wave;
    internal void Reset(GM? game=null)
    {
        foreach(var raider in _alive.Values)Restore(raider);
        _alive.Clear();_game=game;_nextWave=Time.time+6;_wave=0;
    }
    internal void Tick(GM game)
    {
        if(_game==null||_game.Pointer!=game.Pointer)Reset(game);
        if((int)game.PlayerOne.CharacterType<5000||(int)game.PlayerOne.CharacterType>=6000)return;
        EnsureFrames();
        foreach(var pair in new List<KeyValuePair<IntPtr,Raider>>(_alive))
        {
            var r=pair.Value;
            if(r.Enemy==null||!r.Enemy.gameObject.activeInHierarchy||r.Enemy.IsDead)
            {Restore(r);_alive.Remove(pair.Key);continue;}
            int frame=(int)(Time.time*7+r.Offset)%4;
            float distance=float.MaxValue;
            foreach(var hero in game.MainPlayers)if(hero!=null&&!hero.IsDead)distance=Mathf.Min(distance,Vector2.Distance(hero.transform.position,r.Enemy.transform.position));
            var animation=distance<.48f&&r.Kind==0?_frames![3]:_frames![r.Kind];
            r.Enemy.EnemyRenderer.sprite=animation[frame];
        }
        if(!game.IsGameRunning||game.IsPaused||Time.time<_nextWave||_alive.Count>=48)return;
        _nextWave=Time.time+15;_wave++;
        int count=Math.Min(4+(int)(game.SurvivedSeconds/90),10);
        for(int i=0;i<count;i++)
        {
            int kind=(_wave%4==0&&i==0)?2:(i%3==0?1:0);
            var target=game.MainPlayers[i%game.MainPlayers.Count];
            if(target==null)target=game.PlayerOne;
            float angle=(i/(float)count+UnityEngine.Random.value*.15f)*Mathf.PI*2;
            var center=target.transform.position;
            var pos=new Vector2(center.x+Mathf.Cos(angle)*3.6f,center.y+Mathf.Sin(angle)*3.6f);
            var obj=game.Stage.SpawnEnemy(kind==2?EnemyType.WS_40K_ORK_NOB_A:EnemyType.WS_40K_ORK_BOY_A,pos);
            if(obj==null)continue;
            var enemy=obj.GetComponent<Enemy>();if(enemy==null)continue;
            var raider=new Raider{Enemy=enemy,Kind=kind,Offset=UnityEngine.Random.value*4,Animation=enemy._SpriteAnimation!=null&&enemy._SpriteAnimation.enabled,Wiggle=enemy._shouldWiggle};
            if(enemy._SpriteAnimation!=null)enemy._SpriteAnimation.enabled=false;
            enemy._shouldWiggle=false;
            float health=(kind==2?2.5f:kind==1?1.8f:1.25f);
            enemy._maxHp*=health;enemy.Hp=enemy._maxHp;
            enemy.AttackPowerModifier*=kind==2?1.3f:1.1f;
            enemy.Speed*=kind==1?.9f:1.1f;
            enemy.EnemyRenderer.sprite=_frames![kind][0];
            _alive[enemy.Pointer]=raider;
        }
        Plugin.Logger.LogInfo("Ork raider wave "+_wave+": "+_alive.Count+" active, custom animated sprites.");
    }
    private void EnsureFrames()
    {
        if(_frames!=null)return;
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("WarhammerCoop.ork-raiders.png");
        if(stream==null)throw new FileNotFoundException("Ork raider sprite sheet is missing");
        using var bytes=new MemoryStream();stream.CopyTo(bytes);var texture=BannerLoader.LoadBytes(bytes.ToArray());
        int width=texture.width/4,height=texture.height/4;_frames=new Sprite[4][];
        for(int row=0;row<4;row++)
        {
            _frames[row]=new Sprite[4];
            for(int col=0;col<4;col++)
            {
                var sprite=Sprite.Create(texture,new Rect(col*width,(3-row)*height,width,height),new Vector2(.5f,.11f),width*2);
                sprite.name="Coop_OrkRaider_"+row+"_"+col;_frames[row][col]=sprite;
            }
        }
    }
    private static void Restore(Raider r)
    {
        if(r.Enemy==null)return;
        if(r.Enemy._SpriteAnimation!=null)r.Enemy._SpriteAnimation.enabled=r.Animation;
        r.Enemy._shouldWiggle=r.Wiggle;
    }
    private sealed class Raider
    {internal Enemy Enemy=null!;internal int Kind;internal float Offset;internal bool Animation,Wiggle;}
}

