extern alias Game;
using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Enemy=Game::VampireSurvivors.Objects.Characters.EnemyController;

namespace WarhammerCoop;

public sealed partial class GameplayRuntime
{
    private static void InstallResumeSafety()
    {
        var harmony=new Harmony("local.warhammercoop.resume");
        var postfix=new HarmonyMethod(typeof(GameplayRuntime).GetMethod(nameof(AfterRewardMenu),BindingFlags.Static|BindingFlags.NonPublic));
        harmony.Patch(AccessTools.Method(typeof(Game::VampireSurvivors.GameStateLevelUp),"OnExit"),postfix:postfix);
        harmony.Patch(AccessTools.Method(typeof(Game::VampireSurvivors.GameStateTreasure),"OnExit"),postfix:postfix);
    }

    private static void AfterRewardMenu()
    {
        var runtime=Instance;
        if(runtime==null||runtime._channel==null||!runtime._channel.IsHost||!runtime._runActive||runtime._game==null)return;
        // One authoritative native reaction at menu exit. Use the game's timed
        // protection and knockback reaction, without GetDamaged, health edits,
        // kills, artificial weapon hits, or moving transforms through walls.
        runtime._game.SetPlayersInvulForMillisecondsAndRestoreTints(750);
        var heroes=runtime._heroes.Values.Append(runtime._hostHero!).Where(h=>h!=null&&!h._isDead&&h.CurrentHp>0).ToArray();
        PushRewardEnemies(heroes.Select(h=>(Vector2)h.transform.position).ToArray());
    }
    private static void PushRewardEnemies(Vector2[] centres)
    {
        foreach(var enemy in UnityEngine.Object.FindObjectsOfType<Enemy>())
        {
            if(enemy==null||enemy.IsDead||!enemy.gameObject.activeInHierarchy||enemy.CurrentEnemyData==null||enemy.CurrentEnemyData.immuneToKnockback)continue;
            if(!centres.Any(p=>(p-(Vector2)enemy.transform.position).sqrMagnitude<=1))continue;
#if COOP_TEST
            float before=enemy.Hp;
#endif
            enemy._damageKb=Math.Max(1,enemy._damageKb);
            enemy.OnGetDamaged(Game::VampireSurvivors.Data.HitVfxType.None,true);
            if(centres.Length==1&&enemy.body!=null){
                var away=((Vector2)enemy.transform.position-centres[0]).normalized;
                if(away.sqrMagnitude>.01f)enemy.body._velocity=new Unity.Mathematics.float2(away.x*2,away.y*2);
            }
#if COOP_TEST
            Plugin.Logger.LogInfo("TEST reward knockback enemy="+enemy.GetInstanceID()+" hp="+before+" -> "+enemy.Hp+" receiving="+enemy._receivingDamage);
#endif
        }

    }
}
