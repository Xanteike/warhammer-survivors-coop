using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace WarhammerCoop;

internal static class BannerLoader
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSpan { internal IntPtr Begin; internal int Length; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool LoadPng(IntPtr nativeTexture,ref NativeSpan bytes,[MarshalAs(UnmanagedType.I1)]bool markNonReadable);

    internal static Texture2D Load()
    {
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("WarhammerCoop.coop-banner.png");
        if(stream==null)throw new FileNotFoundException("Embedded Co-op banner is missing.");
        using var buffer=new MemoryStream();stream.CopyTo(buffer);return LoadBytes(buffer.ToArray());
    }
    internal static Texture2D LoadBytes(byte[] data)
    {
        // Unity 6's stripped managed LoadImage wrapper cannot pin ReadOnlySpan<T>.
        // Use the engine's documented injected binding shape with a pinned buffer.
        IntPtr function=IL2CPP.il2cpp_resolve_icall("UnityEngine.ImageConversion::LoadImage_Injected");
        if(function==IntPtr.Zero)throw new MissingMethodException("Unity image decoder binding is unavailable.");
        var load=Marshal.GetDelegateForFunctionPointer<LoadPng>(function);
        var texture=new Texture2D(2,2);
        var pin=GCHandle.Alloc(data,GCHandleType.Pinned);
        try
        {
            var span=new NativeSpan{Begin=pin.AddrOfPinnedObject(),Length=data.Length};
            if(!load(texture.m_CachedPtr,ref span,false))throw new InvalidDataException("Cannot decode the Co-op banner.");
            texture.filterMode=FilterMode.Point;
            return texture;
        }
        finally{pin.Free();}
    }
}
