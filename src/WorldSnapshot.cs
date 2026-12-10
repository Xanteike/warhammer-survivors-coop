using System;
using System.Collections.Generic;
using System.Linq;

namespace WarhammerCoop;

internal readonly struct WorldSprite
{
    internal readonly RenderState State;
    internal readonly float MinX,MinY,MaxX,MaxY;
    internal readonly bool Essential;
    internal WorldSprite(RenderState state,float minX,float minY,float maxX,float maxY,bool essential)
    {State=state;MinX=minX;MinY=minY;MaxX=maxX;MaxY=maxY;Essential=essential;}
}

internal static class WorldSnapshot
{
    // 58 bytes per sprite: even incompressible frames fit below the realtime
    // encoded limit. Simulation and damage remain authoritative for ALL enemies.
    internal const int MaxSprites=4096;
    internal static CombatFrame ForPeer(CombatFrame source,IReadOnlyList<WorldSprite> sprites,
        float x,float y,float halfWidth,float halfHeight)
    {
        var visible=new List<WorldSprite>();
        foreach(var sprite in sprites)
            if(sprite.Essential||(sprite.MaxX>=x-halfWidth&&sprite.MinX<=x+halfWidth&&
                sprite.MaxY>=y-halfHeight&&sprite.MinY<=y+halfHeight))visible.Add(sprite);
        if(visible.Count>MaxSprites)
            visible=visible.OrderByDescending(s=>s.Essential)
                .ThenBy(s=>Distance(s,x,y)).ThenBy(s=>s.State.Id).Take(MaxSprites).ToList();
        return new CombatFrame{Scene=source.Scene,Tick=source.Tick,Ortho=source.Ortho,ScriptedCamera=source.ScriptedCamera,CameraX=source.CameraX,CameraY=source.CameraY,CameraZ=source.CameraZ,
            Enemies=source.Enemies,Elapsed=source.Elapsed,Phase=source.Phase,Players=source.Players,Warnings=source.Warnings,
            Sprites=visible.Select(s=>s.State).ToList()};
    }
    private static float Distance(WorldSprite s,float x,float y)
    {
        float dx=Math.Max(0,Math.Max(s.MinX-x,x-s.MaxX));
        float dy=Math.Max(0,Math.Max(s.MinY-y,y-s.MaxY));
        return dx*dx+dy*dy;
    }
}
