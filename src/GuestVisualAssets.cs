using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace WarhammerCoop;

// Load the installed game's visual resources without constructing its simulation.
// SceneContext runs before ordinary Awake callbacks. Deactivate the roots there,
// rather than parking an AsyncOperation at 90% and blocking Unity's load queue.
internal static class GuestVisualAssets
{
    private static bool _installed,_loading;
    private static int _sceneHandle;
    private static AsyncOperation? _operation;
    internal static bool Ready=>_sceneHandle!=0&&_operation!=null&&_operation.isDone;
    internal static void Ensure()
    {
        if(_operation!=null)return;
        if(!_installed)
        {
            new Harmony("local.warhammercoop.visual-assets").Patch(
                AccessTools.Method(typeof(Zenject.SceneContext),"Awake"),
                prefix:new HarmonyMethod(typeof(GuestVisualAssets).GetMethod(nameof(ContextAwake),BindingFlags.NonPublic|BindingFlags.Static)));
            SceneManager.sceneLoaded+=(UnityEngine.Events.UnityAction<Scene,LoadSceneMode>)Loaded;
            _installed=true;
        }
        _loading=true;
        try{_operation=SceneManager.LoadSceneAsync("WilsonGameplay",LoadSceneMode.Additive);}
        catch{_loading=false;throw;}
    }
    private static bool ContextAwake(Zenject.SceneContext __instance)
    {
        if(!_loading||__instance.gameObject.scene.name!="WilsonGameplay")return true;
        var scene=__instance.gameObject.scene;_sceneHandle=scene.handle;
        foreach(var root in scene.GetRootGameObjects())root.SetActive(false);
        return false;
    }
    private static void Loaded(Scene scene,LoadSceneMode mode)
    {
        if(!_loading||scene.handle!=_sceneHandle)return;
        _loading=false;
        Plugin.Logger.LogInfo("Guest visual resources ready; native gameplay scene remains inactive.");
    }
    private static readonly Dictionary<(string Name,string Shader),Material> Materials=new();
    private static float _nextMaterialScan;
    internal static void ClearMaterialIndex(){Materials.Clear();_nextMaterialScan=0;}
    private static string MaterialName(string name)=>name.Replace(" (Instance)","").Replace(" (Clone)","");
    internal static Material? FindMaterial(string name,string shader)
    {
        var key=(MaterialName(name),shader);
        if(Materials.TryGetValue(key,out var found)&&found!=null)return found;
        if(Time.unscaledTime<_nextMaterialScan)return null;
        _nextMaterialScan=Time.unscaledTime+2;
        Materials.Clear();
        foreach(var material in Resources.FindObjectsOfTypeAll<Material>()){
            if(material==null||material.shader==null)continue;
            var materialKey=(MaterialName(material.name),material.shader.name);
            Materials.TryAdd(materialKey,material);
        }
        return Materials.TryGetValue(key,out found)?found:null;
    }
    internal static ParticleSystem? FindParticle(string path)
    {
        if(!Ready)return null;
        return Resources.FindObjectsOfTypeAll<ParticleSystem>().FirstOrDefault(p=>p!=null&&p.gameObject.scene.handle==_sceneHandle&&Path(p.transform)==path);
    }
    internal static string Path(Transform transform)
    {
        string path=transform.name;
        for(var parent=transform.parent;parent!=null;parent=parent.parent)path=parent.name+"/"+path;
        return path;
    }
}
