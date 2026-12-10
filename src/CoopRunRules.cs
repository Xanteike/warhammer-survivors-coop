using System;

namespace WarhammerCoop;

internal static class CoopRunRules
{
    // Baseline weapon AND passive capacity, before native character bonuses.
    internal static int EquipmentSlots(int players)=>Math.Clamp(players,1,4) switch
    {1=>6,2=>4,3=>3,_=>2};
}
