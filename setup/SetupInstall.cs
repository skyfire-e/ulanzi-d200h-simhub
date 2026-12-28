using System;
using System.IO;
using System.Diagnostics;
using System.ComponentModel;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using Microsoft.Win32;

namespace Vovania.Deck
{
    internal static class Deployment
    {
        internal const string HostFile="SimHubWPF.exe";
        const string Reference="SimHub.Plugins.dll";
        internal const string Switch="--put-simhub-module";
        const string Backup="Vovania.D200H.dll.previous";
        const uint FileListDirectory=1, OpenExisting=3, ShareReadWrite=3;
        const uint OpenDirectory=0x02000000, OpenReparsePoint=0x00200000;
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
        static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,
            uint creation,uint flags,IntPtr template);
        internal static bool IsAdmin(){
            using(var id=WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        internal static string RunningPath(){
            var procs=Process.GetProcessesByName("SimHubWPF");
            try{
                if(procs.Length==0)return null;
                try{return procs[0].MainModule.FileName??"";}catch{return "";}
            }finally{foreach(var p in procs)p.Dispose();}
        }
        internal static void RequireClosed(){
            if(RunningPath()!=null)throw new InvalidOperationException("Exit SimHub from the system tray and try again. You can leave Setup open.");
        }
        internal static string Find()
        {
            var candidates=new List<string>();
            var current=RunningPath();
            if(!string.IsNullOrWhiteSpace(current))candidates.Add(current);
            foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64}){
                foreach(var root in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser}){
                    try{
                        using(var key=RegistryKey.OpenBaseKey(root,view))
                        using(var uninstall=key.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SimHub_is1",false)){
                            var loc=uninstall?.GetValue("InstallLocation") as string;
                            if(!string.IsNullOrWhiteSpace(loc))candidates.Add(Path.Combine(loc,HostFile));
                        }
                    }catch(Exception){}
                }
            }
            foreach(string root in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Files.Local}){
                if(!String.IsNullOrEmpty(root))candidates.Add(Path.Combine(root,"SimHub",HostFile));
            }
            foreach(string path in candidates){
                try{return Path.Combine(VerifyHost(path),HostFile);}catch{}
            }
            return "";
        }
        internal static string VerifyHost(string path,bool resolveLinks=true)
        {
            if(string.IsNullOrWhiteSpace(path))throw new IOException("Choose SimHubWPF.exe from the SimHub installation folder.");
            string full=Path.GetFullPath(Commands.Resolve(path));
            if(!Path.GetFileName(full).Equals(HostFile,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Select SimHubWPF.exe from the SimHub installation folder.");
            string dir=Path.GetDirectoryName(full);
            if(resolveLinks)dir=ResolveDirectory(dir);
            CheckDirectory(dir);
            CheckHostFiles(dir);
            return dir;
        }
        static void CheckHostFiles(string dir){
            string full=Path.Combine(dir,HostFile);
            if(!Files.IsFile(full))throw new IOException("Select SimHubWPF.exe in the installed SimHub folder.");
            var sdk=Path.Combine(dir,Reference);
            if(!Files.IsFile(sdk))throw new IOException("The SimHub folder is missing "+Reference+".");
            var name=AssemblyName.GetAssemblyName(sdk);
            if(name.Name!="SimHub.Plugins" || name.Version.Major!=1)
                throw new IOException("Check your SimHub version. The plugin targets the SDK from SimHub 9.13.15.");
            if(AssemblyName.GetAssemblyName(full).Name!="SimHubWPF")throw new IOException("This file is not the SimHub executable.");
        }
        static string ResolveDirectory(string dir){
            CheckLocalDrive(dir);
            const string prefix=@"\\?\";
            string final=DocumentEntry.FinalDirectory(dir);
            if(!final.StartsWith(prefix,StringComparison.Ordinal))
                throw new IOException("Could not resolve the SimHub folder on a local drive.");
            final=final.Substring(prefix.Length);
            CheckLocalDrive(final);
            return final;
        }
        static Exception DirectoryError(string dir,int error){
            string message="Could not open the SimHub folder. Windows error "+error+". "+dir;
            return error==5?(Exception)new UnauthorizedAccessException(message):new IOException(message);
        }
        static void CheckLocalDrive(string dir){
            string root=Path.GetPathRoot(dir);
            if(root==null||root.Length!=3||root[1]!=':'||root[2]!='\\'||new DriveInfo(root).DriveType==DriveType.Network)
                throw new IOException("Choose a SimHub folder on a local drive.");
        }
        static void CheckDirectory(string dir){
            CheckLocalDrive(dir);
            var info=new DirectoryInfo(dir);
            for(;info!=null;info=info.Parent){
                CheckOrdinaryDirectory(info.FullName);
            }
        }
        static void CheckOrdinaryDirectory(string dir){
            if((File.GetAttributes(dir)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=FileAttributes.Directory)
                throw new IOException("The resolved SimHub folder has changed. Select SimHubWPF.exe again.");
        }
        static void PinDirectory(string dir,List<SafeFileHandle> pins){
            // Hold the canonical path root-first without FILE_SHARE_DELETE so a
            // directory cannot be replaced by a junction during elevated writes.
            var ancestors=new Stack<string>();
            for(var info=new DirectoryInfo(dir);info!=null;info=info.Parent)ancestors.Push(info.FullName);
            foreach(string path in ancestors){
                var folder=CreateFileW(path,FileListDirectory,ShareReadWrite,IntPtr.Zero,OpenExisting,
                    OpenDirectory|OpenReparsePoint,IntPtr.Zero);
                pins.Add(folder);
                if(folder.IsInvalid)throw DirectoryError(path,Marshal.GetLastWin32Error());
                CheckOrdinaryDirectory(path);
            }
        }
        internal static string Version(string path){
            var info=FileVersionInfo.GetVersionInfo(path);return info.ProductVersion??info.FileVersion??"";
        }
        internal static SdkCheck Probe(string dir)
        {
            // Metadata only. Never run vendor code or probe SDK methods in the UAC child.
            try{
                foreach(var framework in new[]{typeof(INotifyPropertyChanged),typeof(Enumerable),
                    typeof(System.Windows.Controls.Control),typeof(System.Windows.Media.ImageSource)})
                    Assembly.ReflectionOnlyLoad(framework.Assembly.FullName);
                var api=Assembly.ReflectionOnlyLoad(Files.Read(Path.Combine(dir,Reference),96*1024*1024));
                return SdkCheck.Inspect(fullName=>{
                    Type type=api.GetType(fullName,false);
                    if(type==null||!type.IsVisible)return null;
                    MethodInfo[] methods=null;
                    return (name,count)=>{
                        if(methods==null)methods=type.GetMethods(BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public);
                        return methods.Any(m=>m.Name==name&&m.GetParameters().Length==count);
                    };
                });
            }catch(Exception){return SdkCheck.Unknown;}
        }
        internal static void Install(Layout model,string dir,string source,string expectedTarget,string expectedSource)
        {
            RequireClosed();
            CheckDirectory(dir);
            Probe(dir).Require();
            Files.Profiles.Install(model.Copy(),source,Artwork.Validate,expectedTarget,expectedSource,()=>Deploy(dir));
        }
        static void Deploy(string dir)
        {
            try{WriteModule(dir);return;}
            catch(UnauthorizedAccessException){if(IsAdmin())throw;}
            catch(System.Security.SecurityException){if(IsAdmin())throw;}
            // A restricted second invocation can write only this binary's own
            // embedded DLL. It never reads a layout, writes HKCU, or launches apps.
            string self=Assembly.GetExecutingAssembly().Location;
            if(dir.Contains("\"") || dir.EndsWith("\\"))throw new IOException("Check the SimHub folder.");
            var info=new ProcessStartInfo(self,Switch+" \""+dir+"\""){
                WorkingDirectory=Environment.SystemDirectory,UseShellExecute=true,Verb="runas"
            };
            try{
                using(var child=Process.Start(info)){
                    if(child==null)throw new IOException("Windows could not start copying the DLL.");
                    child.WaitForExit();
                    if(child.ExitCode!=0)throw new IOException("Could not install the DLL. Check access to the SimHub folder and try again.");
                }
            }catch(Win32Exception ex)when(ex.NativeErrorCode==1223){
                throw new IOException("The DLL copy was canceled. Setup did not finish.");
            }
            // The child verifies before reporting success. Do not start a
            // second verification after the elevated transaction has closed.
        }
        static bool Matches(string path,byte[] source)=>Files.IsFile(path)&&Files.Read(path,16*1024*1024).SequenceEqual(source);
        internal static void WriteModule(string dir)
        {
            RequireClosed();
            dir=VerifyHost(Path.Combine(dir,HostFile),resolveLinks:false);
            var pins=new List<SafeFileHandle>();
            try{
                if(IsAdmin()){
                    PinDirectory(dir,pins);
                    CheckHostFiles(dir);
                }
                PutModule(dir);
            }finally{
                for(int i=pins.Count-1;i>=0;i--)pins[i].Dispose();
            }
        }
        static void PutModule(string dir){
            string target=Path.Combine(dir,Files.PluginFile);
            string backup=Path.Combine(dir,Backup);
            byte[] dll=Files.Resource(Files.PluginFile);
            if(Matches(target,dll))return;
            var files=new FileSet();
            if(File.Exists(target)){
                if(!Files.IsFile(target)||AssemblyName.GetAssemblyName(target).Name!="Vovania.D200H")
                    throw new IOException("The folder contains a DLL with the same name from another publisher.");
                byte[] prior=null;
                if(File.Exists(backup)){
                    if(!Files.IsFile(backup)||AssemblyName.GetAssemblyName(backup).Name!="Vovania.D200H")
                        throw new IOException("Check the backup file "+Backup+".");
                    prior=Files.Read(backup);
                }
                var old=Files.Read(target,16*1024*1024);
                files.Pair(target,old,dll,backup,prior);
            }else files.Schedule(target,dll,b=>false);
            // Same code and same identity for write, read-back and rollback.
            files.Apply(RequireClosed);
        }
    }
}
