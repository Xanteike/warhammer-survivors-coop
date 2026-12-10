using System;
using System.IO;

namespace WarhammerCoop;
internal static class Diagnostics
{
    private static DateTime _nextWarning;
    internal static void Write(string name,string text)
    {
        try{File.WriteAllText(Path.Combine(Plugin.ModRoot,name),text);}
        catch(Exception e) when(e is IOException||e is UnauthorizedAccessException)
        {
            // A locked diagnostic text file must not stop gameplay or Steam.
            if(DateTime.UtcNow<_nextWarning)return;_nextWarning=DateTime.UtcNow.AddSeconds(30);
            Plugin.Logger.LogWarning("Could not write co-op diagnostics: "+e.GetType().Name);
        }
    }
}
