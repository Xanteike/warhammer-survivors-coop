using System;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;

namespace WarhammerCoop;

[BepInPlugin("local.warhammercoop", "Warhammer Co-op", "0.3.28")]
public sealed class Plugin : BasePlugin
{
    internal static ManualLogSource Logger = null!;
    internal static string ModRoot = "";
    public override void Load() => Start(this);

    public static void Start(BasePlugin host)
    {
        Logger = host.Log;
        if (!Environment.GetCommandLineArgs().Any(x => x.Equals("--wh-coop",StringComparison.OrdinalIgnoreCase)))
        { Logger.LogInfo("Co-op disabled. Use --wh-coop in Steam launch options to enable it."); return; }
        ModRoot = Path.Combine(Paths.GameRootPath,"mods","WarhammerCoop");
        try { SaveIsolation.Install(); }
        catch (Exception e)
        {
            Logger.LogFatal("Cannot isolate Co-op saves. Stopping modded launch: " + e);
            UnityEngine.Application.Quit();
            throw;
        }
        CoopMenu.InstallRunPicker();
        host.AddComponent<CoopMenu>();
        if(Environment.GetCommandLineArgs().Contains("--wh-coop-diagnostics"))host.AddComponent<GameplayProbe>();
        host.AddComponent<GameplayRuntime>();
        Logger.LogInfo("Co-op development: isolated campaign and experimental host-authoritative combat replication.");
    }
}




