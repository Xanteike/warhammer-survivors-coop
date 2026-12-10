using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyVersion("1.0.0.0")]
internal static class CoopInstaller
{
    const string Url="https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip";
    const string Hash="5B63D7D0E92A2448CCD13B738FF95FF1CC1026C6D718555D4DF8E6C824953AC4";
    static string Root=Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
    static string Arg(string[] args,string name){int i=Array.IndexOf(args,name);return i>=0&&i+1<args.Length?args[i+1]:null;}
    [STAThread] static int Main(string[] args)
    {
        bool quiet=args.Contains("--quiet");
        try
        {
            string game=Arg(args,"--game");
            if(game==null&&File.Exists(Path.Combine(Root,"WarhammerSurvivors.exe")))game=Root;
            if(game==null)
            {
                if(quiet)throw new Exception("Specify --game for noninteractive installation.");
                using(var choose=new FolderBrowserDialog{Description="Select the game folder containing WarhammerSurvivors.exe (Steam > Manage > Browse local files).",ShowNewFolderButton=false})
                {if(choose.ShowDialog()!=DialogResult.OK)return 1;game=choose.SelectedPath;}
            }
            game=Path.GetFullPath(game);
            if(!File.Exists(Path.Combine(game,"WarhammerSurvivors.exe")))throw new Exception("Select the installed game folder containing WarhammerSurvivors.exe.");
            string archive=Arg(args,"--loader-archive");
            if(quiet){Install(game,archive,s=>{});return 0;}
            Application.EnableVisualStyles();
            var form=new Form{Text="Warhammer Co-op Installer",Width=620,Height=220,StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false};
            var label=new Label{Left=22,Top=22,Width=565,Height=80,Text="Preparing installation..."};form.Controls.Add(label);
            var close=new Button{Left=445,Top=115,Width=140,Height=35,Text="Close",Enabled=false};close.Click+=(s,e)=>form.Close();form.Controls.Add(close);
            bool busy=true;form.FormClosing+=(s,e)=>{if(busy)e.Cancel=true;};
            form.Shown+=(s,e)=>Task.Factory.StartNew(()=>{
                Action<string> status=t=>form.BeginInvoke((Action)(()=>label.Text=t));
                try{Install(game,archive,status);status("Installed. In Steam, open Properties > Launch Options and enter:\r\n--wh-coop\r\nAll players need the same mod version.");}
                catch(Exception error){status("Error: "+error.Message);}
                finally{form.BeginInvoke((Action)(()=>{busy=false;close.Enabled=true;}));}
            });
            Application.Run(form);return 0;
        }
        catch(Exception error)
        {
            try{File.WriteAllText(Path.Combine(Root,"install-error.txt"),error.ToString());}catch{}
            if(!quiet)MessageBox.Show(error.Message,"Warhammer Co-op installation failed",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 2;
        }
    }
    static void Install(string game,string archive,Action<string> status)
    {
        string payload=Path.Combine(Root,"mods","WarhammerCoop","WarhammerCoop.dll");
        string bootstrap=Path.Combine(Root,"BepInEx","plugins","WarhammerCoopBootstrap.dll");
        if(!File.Exists(payload)||!File.Exists(bootstrap))throw new Exception("Extract the entire ZIP before running Install.exe.");
        string core=Path.Combine(game,"BepInEx","core","BepInEx.Unity.IL2CPP.dll");
        if(!File.Exists(core))
        {
            if(File.Exists(Path.Combine(game,"winhttp.dll"))||Directory.Exists(Path.Combine(game,"dotnet"))||Directory.Exists(Path.Combine(game,"BepInEx","core")))
                throw new Exception("The installed loader is incompatible or incomplete. This mod requires BepInEx 6 Unity IL2CPP x64.");
            string stage=Path.Combine(Path.GetTempPath(),"WarhammerCoop-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stage);
            if(archive==null)
            {
                status("Downloading BepInEx. This may take a few minutes.");
                archive=Path.Combine(stage,"BepInEx.zip");ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                using(var client=new WebClient())client.DownloadFile(Url,archive);
            }
            using(var sha=SHA256.Create())using(var stream=File.OpenRead(archive))
                if(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")!=Hash)throw new Exception("The BepInEx checksum did not match. Installation stopped.");
            status("Installing BepInEx...");string unpack=Path.Combine(stage,"unpacked");Directory.CreateDirectory(unpack);
            using(var zip=ZipFile.OpenRead(archive))
            {
                foreach(var entry in zip.Entries)
                {
                    string path=Path.GetFullPath(Path.Combine(unpack,entry.FullName));
                    if(!path.StartsWith(unpack+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new Exception("Invalid path in loader archive.");
                    if(entry.FullName.EndsWith("/")){Directory.CreateDirectory(path);continue;}
                    Directory.CreateDirectory(Path.GetDirectoryName(path));entry.ExtractToFile(path);
                }
            }
            foreach(string name in new[]{"BepInEx","dotnet","winhttp.dll","doorstop_config.ini",".doorstop_version"})
            {
                string from=Path.Combine(unpack,name),to=Path.Combine(game,name);
                if(Directory.Exists(from))CopyTree(from,to,false);
                else if(File.Exists(from)){if(File.Exists(to))throw new Exception("A file already exists at the installation path: "+name);File.Copy(from,to);}
            }
        }
        if(AssemblyName.GetAssemblyName(core).Version.Major!=6)throw new Exception("BepInEx 6 Unity IL2CPP x64 is required.");
        status("Installing Warhammer Co-op...");
        string mod=Path.Combine(game,"mods","WarhammerCoop");Directory.CreateDirectory(mod);
        string legacy=Path.Combine(game,"BepInEx","plugins","WarhammerCoop.dll");
        if(File.Exists(legacy))throw new Exception("Move the old WarhammerCoop.dll out of BepInEx/plugins before installing.");
        CopyFile(payload,Path.Combine(mod,"WarhammerCoop.dll"),true);
        string plugins=Path.Combine(game,"BepInEx","plugins");Directory.CreateDirectory(plugins);
        CopyFile(bootstrap,Path.Combine(plugins,"WarhammerCoopBootstrap.dll"),true);
    }
    static void CopyFile(string from,string to,bool overwrite)
    {if(string.Equals(Path.GetFullPath(from),Path.GetFullPath(to),StringComparison.OrdinalIgnoreCase))return;File.Copy(from,to,overwrite);}
    static void CopyTree(string from,string to,bool overwrite)
    {
        Directory.CreateDirectory(to);
        foreach(string file in Directory.GetFiles(from))CopyFile(file,Path.Combine(to,Path.GetFileName(file)),overwrite);
        foreach(string dir in Directory.GetDirectories(from))CopyTree(dir,Path.Combine(to,Path.GetFileName(dir)),overwrite);
    }
}
