extern alias Game;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Saves = Game::VampireSurvivors.Framework.Saves;
using Storage = Game::VampireSurvivors.Framework.Platforms.Saves;
using Standalone = Game::VampireSurvivors.Framework.Platforms.Standalone;
using SteamPlatform = Game::VampireSurvivors.Framework.Platforms.SteamworksIntegration;

namespace WarhammerCoop;

internal static class SaveIsolation
{
    private static Standalone.StandaloneStorage? _storage;
    private static Storage.IPlatformSaveUtils? _interface;
    private static Harmony? _harmony;
    internal static string SaveRoot = "";
    private static string _canonicalRoot="";
    private static bool _replica;

    internal static void Install()
    {
        SaveRoot = Path.GetFullPath(Path.Combine(Plugin.ModRoot,"saves","shared-campaign"));
        _canonicalRoot=SaveRoot;
        Directory.CreateDirectory(SaveRoot);
        string info=Path.Combine(SaveRoot,"campaign.json");
        if (!File.Exists(info)) File.WriteAllText(info,"{\"format\":1,\"id\":\""+Guid.NewGuid().ToString("N")+"\",\"authority\":\"host\"}");
        _harmony = new Harmony("local.warhammercoop.saves");
        Prefix(typeof(Standalone.StandaloneStorage),"GetTargetPath",nameof(TargetPath));
        Prefix(typeof(Standalone.StandaloneStorage),"GetTargetSavePath",nameof(TargetPath));
        Prefix(typeof(Saves.SaveSystem),"get_SaveUtil",nameof(UseIsolatedStorage));
        Prefix(typeof(Saves.SaveSystem),"Save",nameof(SaveIsolated));
        // Do not patch account field getters: IL2CPP folds their native machine
        // code together with unrelated getters, including JSON library getters.
        // Never migrate vanilla saves or write Steam Cloud during a Co-op launch.
        Prefix(typeof(Saves.PhaserSaveDataUtils),"LoadSaveFiles",nameof(NoLegacyMigration));
        Prefix(typeof(SteamPlatform.SteamworksCloudStorage),"SetBlob",nameof(BlockCloudWrite));
        Plugin.Logger.LogInfo("Co-op campaign storage isolated at " + SaveRoot);
    }

    internal static void ActivateReplica(string folder)
    {
        string allowed=Path.GetFullPath(Path.Combine(Plugin.ModRoot,"saves","replicas"))+Path.DirectorySeparatorChar;
        folder=Path.GetFullPath(folder);
        if(!folder.StartsWith(allowed,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Invalid replica path.");
        byte[] bytes=File.ReadAllBytes(Path.Combine(folder,"SaveData.sav"));
        if(Saves.SaveUtils.TryParseData(bytes)==null)throw new InvalidDataException("Host save is not valid game data.");
        Switch(folder,true);
    }

    internal static void RestoreHost()
    {if(_replica)Switch(_canonicalRoot,false);}

    private static void Switch(string folder,bool replica)
    {
        _storage?.Close();_storage=null;_interface=null;SaveRoot=folder;_replica=replica;
        var app=Game::VampireSurvivors.AppStateMachine.Instance;
        if(app!=null && app.Options!=null)
            Saves.SaveSystem.LoadAsync(app.Options,(Il2CppSystem.Action<Storage.StorageResult>)
                ((Storage.StorageResult result)=>Plugin.Logger.LogInfo("Campaign profile load: "+result)));
    }

    private static bool SaveIsolated(Game::VampireSurvivors.Data.PlayerOptionsData data,bool createBackup)
    {
        if(_replica)return false;
        // Native IL2CPP callers may inline the platform getter; intercept the
        // complete save entry point so commits cannot bypass isolated storage.
        byte[] bytes=Saves.SaveUtils.GetSerializedPlayerData(data).ToArray();
        if(bytes.Length==0)throw new InvalidDataException("Cannot serialize the Co-op campaign.");
        Directory.CreateDirectory(SaveRoot);
        string file=Path.Combine(SaveRoot,"SaveData.sav"),temp=file+".commit.tmp";
        if(createBackup&&File.Exists(file))File.Copy(file,Path.Combine(SaveRoot,"SaveData.bak.sav"),true);
        File.WriteAllBytes(temp,bytes);File.Move(temp,file,true);
        Plugin.Logger.LogInfo("Co-op campaign committed locally ("+bytes.Length+" bytes).");
        return false;
    }

    private static void Prefix(Type type,string name,string prefix)
    {
        var target=AccessTools.Method(type,name) ?? throw new MissingMethodException(type.FullName,name);
        var patch=typeof(SaveIsolation).GetMethod(prefix,BindingFlags.NonPublic|BindingFlags.Static)!;
        _harmony!.Patch(target,prefix:new HarmonyMethod(patch));
    }

    private static bool TargetPath(ref string __result)
    { __result=SaveRoot; return false; }

    private static bool UseIsolatedStorage(ref Storage.IPlatformSaveUtils __result)
    {
        if (_storage == null)
        {
            _storage = new Standalone.StandaloneStorage();
            _storage.InitAsync("WarhammerCoop", "Warhammer Co-op", (Storage.StorageOperationComplete)
                ((Storage.StorageResult result) => {
                    if(result != Storage.StorageResult.Successful) Plugin.Logger.LogError("Campaign storage initialization: "+result);
                }));
            _interface = _storage.Cast<Storage.IPlatformSaveUtils>();
        }
        __result = _interface!;
        return false;
    }

    private static bool NoLegacyMigration(ref Game::VampireSurvivors.Data.PlayerOptionsData __result)
    { __result=null!; return false; }

    private static bool BlockCloudWrite(ref Storage.StorageResult __result)
    {
        Plugin.Logger.LogWarning("Prevented a Steam Cloud save write during isolated Co-op mode.");
        __result=Storage.StorageResult.Failed; return false;
    }
}
