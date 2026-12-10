using System;
using System.Collections.Generic;

namespace WarhammerCoop;

internal static class MapRepeats
{
    // Native four-map stages recycle a 2x2 pool around the host camera.
    // Repeat that pool for remote views, using the same world-space period.
    // A zero period leaves finite stages unchanged.
    internal static IEnumerable<int> Axis(float sourceMin,float sourceMax,float viewMin,float viewMax,float period)
    {
        if(period<=0){if(sourceMax>=viewMin&&sourceMin<=viewMax)yield return 0;yield break;}
        int first=(int)Math.Ceiling((viewMin-sourceMax)/period);
        int last=(int)Math.Floor((viewMax-sourceMin)/period);
        for(int i=first;i<=last;i++)yield return i;
    }
}
