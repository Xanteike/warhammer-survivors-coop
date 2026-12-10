using System;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;

[assembly:AssemblyVersion("0.3.28.0")]
[BepInPlugin("local.warhammercoop.bootstrap","Warhammer Co-op Bootstrap","0.3.28")]
public sealed class CoopBootstrap : BasePlugin
{
    public override void Load()
    {
        if (!Environment.GetCommandLineArgs().Any(x => x.Equals("--wh-coop",StringComparison.OrdinalIgnoreCase)))
        { Log.LogInfo("Vanilla mode: Co-op is disabled."); return; }
        string file=Path.Combine(Paths.GameRootPath,"mods","WarhammerCoop","WarhammerCoop.dll");
        if (!File.Exists(file)) throw new FileNotFoundException("Missing mods/WarhammerCoop/WarhammerCoop.dll",file);
        var assembly=Assembly.LoadFrom(file);
        var start=assembly.GetType("WarhammerCoop.Plugin",true)!.GetMethod("Start",BindingFlags.Public|BindingFlags.Static)!;
        start.Invoke(null,new object[]{this});
    }
}




