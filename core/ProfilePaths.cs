using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Vovania.Deck
{
    internal sealed class ProfilePaths
    {
        internal readonly string Current,Previous,OldCurrent,OldPrevious;
        internal ProfilePaths(string documents,string local)
        {
            if(string.IsNullOrWhiteSpace(documents)||!Path.IsPathRooted(documents))
                throw new DirectoryNotFoundException("Windows did not provide a Documents folder. Check that the folder is accessible.");
            string root=Path.Combine(documents,"SimHub");
            Current=Path.Combine(root,"D200H.json");
            Previous=Path.Combine(root,"D200H.previous.json");
            if(!string.IsNullOrWhiteSpace(local)&&Path.IsPathRooted(local)){
                string old=Path.Combine(local,"Vovania","SimHub-D200H");
                OldCurrent=Path.Combine(old,"layout.json");
                OldPrevious=Path.Combine(old,"previous.json");
            }
        }
        // Only Setup considers v1.0 data. The plugin never changes its active
        // location after the user edits, deletes, or restores a document.
        internal string Initial=>File.Exists(Current)?Current:File.Exists(OldCurrent)?OldCurrent:null;
        internal bool FromOld(string source)=>OldCurrent!=null &&
            string.Equals(source,OldCurrent,StringComparison.OrdinalIgnoreCase);
        internal bool IsCurrent(string source)=>string.Equals(source,Current,StringComparison.OrdinalIgnoreCase);
        internal Layout ReadForSetup(string selected,out string source,out string expectedTarget,out string expectedSource)
        {
            // Remember the managed path even if the user browsed through an
            // alias. The preview and its revision must come from the same read.
            var managed=new[]{Current,Previous,OldCurrent};
            source=selected==null?null:managed.FirstOrDefault(p=>string.Equals(p,selected,StringComparison.OrdinalIgnoreCase));
            if(source==null&&File.Exists(selected))
                source=managed.FirstOrDefault(p=>DocumentEntry.SameDestination(selected,p));
            if(source!=null&&!Files.IsFile(source,true))throw new IOException("Choose a readable layout file.");
            var raw=source==null?null:Files.Read(source);
            expectedTarget=IsCurrent(source)?Files.Hash(raw):Revision(Current);
            expectedSource=raw==null||IsCurrent(source)?null:Files.Hash(raw);
            return raw==null?null:Layout.Read(raw);
        }
        internal void Export(string path,byte[] content,string legacy)
        {
            string full=Path.GetFullPath(path);
            void Check(){
                foreach(string reserved in new[]{Current,Previous,OldCurrent,OldPrevious,legacy}){
                    if(DocumentEntry.SameDestination(full,reserved))
                        throw new IOException("Choose a different export filename. This file is used by a saved layout.");
                }
            }
            Check();
            Files.Atomic(full,content,allowCloud:true,beforeCommit:Check);
        }
        internal static string Revision(string path)
        {
            if(!File.Exists(path))return "missing";
            if(!Files.IsFile(path,true))throw new IOException("The layout file is a link.");
            var info=new FileInfo(path);
            if(info.Length>Files.Limit)return "large-"+info.Length+"-"+info.LastWriteTimeUtc.Ticks;
            return Files.Hash(Files.Read(path));
        }
        static void CheckRevision(string path,string expected){
            if(Revision(path)!=expected)
                throw new IOException("The layout file changed since you opened it. Review and reselect the latest version.");
        }
        internal void Install(Layout doc,string source,Action<Layout> validate,string expectedTarget,string expectedSource,Action deploy)
        {
            var set=Plan(doc,source,validate,expectedTarget,expectedSource);
            set.Install(deploy,Previous,string.Equals(source,Previous,StringComparison.OrdinalIgnoreCase));
        }
        internal FileSet Plan(Layout doc,string source,Action<Layout> validate,string expectedTarget=null,string expectedSource=null)=>
            Plan(doc.Bytes(),source,validate,expectedTarget,expectedSource);
        internal FileSet Plan(byte[] data,string source,Action<Layout> validate,string expectedTarget=null,string expectedSource=null)
        {
            var set=new FileSet(true);
            if(expectedTarget!=null)set.Require(()=>CheckRevision(Current,expectedTarget));
            if(expectedSource!=null)set.Require(()=>CheckRevision(source,expectedSource));
            if(FromOld(source)){
                if(File.Exists(Current))throw new IOException("A D200H layout appeared in Documents. Reopen Setup.");
                if(!File.Exists(Previous)&&File.Exists(OldPrevious)){
                    Layout restored=null;
                    try{
                        restored=Layout.Open(OldPrevious);
                        validate?.Invoke(restored);
                    }catch(Exception){restored=null;}
                    if(restored!=null){
                        string backup=Directory.Exists(Previous)?FileSet.AlternateName(Previous):Previous;
                        set.Schedule(backup,restored.Bytes(),old=>false);
                    }
                }
                set.Schedule(Current,data,old=>false);
            }else set.Profile(data,Current,Previous,validate,keepEquivalent:IsCurrent(source));
            return set;
        }
    }

    // User data can live in OneDrive or in a folder redirected by a junction.
    // Only directories may use a junction. DLL writes use a resolved local path.
    internal static class DocumentEntry
    {
        const uint ShareAll=7, OpenExisting=3, OpenDirectory=0x02000000;
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
        static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,
            uint creation,uint flags,IntPtr template);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
        static extern uint GetFinalPathNameByHandleW(SafeFileHandle file,StringBuilder path,uint size,uint flags);
        [StructLayout(LayoutKind.Explicit,Size=52)]
        struct FileInformation {
            [FieldOffset(28)] internal uint Volume;
            [FieldOffset(44)] internal uint IndexHigh;
            [FieldOffset(48)] internal uint IndexLow;
        }
        [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileInformation info);
        static SafeFileHandle OpenMetadata(string path,bool allowMissing)
        {
            var file=CreateFileW(path,0,ShareAll,IntPtr.Zero,OpenExisting,OpenDirectory,IntPtr.Zero);
            if(!file.IsInvalid)return file;
            int error=Marshal.GetLastWin32Error();
            file.Dispose();
            if(allowMissing&&(error==2||error==3))return null;
            string message="Could not resolve the path. Windows error "+error+". "+path;
            if(error==5)throw new UnauthorizedAccessException(message);
            throw new IOException(message);
        }
        internal static string FinalDirectory(string path)
        {
            using(var folder=OpenMetadata(path,false)){
                var name=new StringBuilder(32768);
                uint length=GetFinalPathNameByHandleW(folder,name,(uint)name.Capacity,0);
                if(length==0||length>=name.Capacity)throw new IOException("Could not resolve the folder "+path+".");
                return name.ToString();
            }
        }
        internal static string DirectoryIdentity(string path)
        {
            if(Environment.OSVersion.Platform!=PlatformID.Win32NT)return Path.GetFullPath(path);
            // OpenMetadata follows junctions. Resolve once per profile, even
            // when different AppData roots lead to the same ProfilesV2.
            using(var folder=OpenMetadata(path,false)){
                if(GetFileInformationByHandle(folder,out FileInformation id)&&id.Volume!=0&&(id.IndexHigh!=0||id.IndexLow!=0))
                    return id.Volume.ToString("X8")+id.IndexHigh.ToString("X8")+id.IndexLow.ToString("X8");
            }
            return FinalDirectory(path);
        }
        static bool SameEntry(string left,string right)
        {
            using(var a=OpenMetadata(left,true)){
                if(a==null)return false;
                using(var b=OpenMetadata(right,true)){
                    if(b==null)return false;
                    if(!GetFileInformationByHandle(a,out FileInformation x)||!GetFileInformationByHandle(b,out FileInformation y))
                        throw new IOException("Could not verify the layout file location.");
                    return x.Volume==y.Volume&&x.IndexHigh==y.IndexHigh&&x.IndexLow==y.IndexLow;
                }
            }
        }
        internal static bool SameDestination(string left,string right)
        {
            if(left==null||right==null)return false;
            left=Path.GetFullPath(left);right=Path.GetFullPath(right);
            if(string.Equals(left,right,StringComparison.OrdinalIgnoreCase))return true;
            if(Environment.OSVersion.Platform!=PlatformID.Win32NT)return false;
            // Existing files can also have hard links. For missing files
            // compare the resolved parent directories and destination names.
            return SameEntry(left,right)||
                (string.Equals(Path.GetFileName(left).TrimEnd(' ','.'),Path.GetFileName(right).TrimEnd(' ','.'),StringComparison.OrdinalIgnoreCase)&&
                 SameEntry(Path.GetDirectoryName(left),Path.GetDirectoryName(right)));
        }
        [StructLayout(LayoutKind.Explicit,Size=592)]
        struct FindData {
            [FieldOffset(0)] internal FileAttributes Attributes;
            [FieldOffset(36)] internal uint Tag;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern IntPtr FindFirstFileW(string path,out FindData data);
        [DllImport("kernel32.dll",ExactSpelling=true)]
        static extern bool FindClose(IntPtr handle);

        internal static bool CloudTag(uint tag)=>(tag&0xffff0fffu)==0x9000001au;
        const uint MountPointTag=0xa0000003u;
        static uint ReparseTag(string path)
        {
            if(Environment.OSVersion.Platform!=PlatformID.Win32NT)return 0;
            IntPtr search=FindFirstFileW(path,out FindData data);
            if(search==new IntPtr(-1))return 0;
            try{return (data.Attributes&FileAttributes.ReparsePoint)!=0?data.Tag:0;}
            finally{FindClose(search);}
        }
        internal static bool Junction(string path,FileAttributes flags)=>
            (flags&(FileAttributes.Directory|FileAttributes.ReparsePoint))==(FileAttributes.Directory|FileAttributes.ReparsePoint)&&
            ReparseTag(path)==MountPointTag;
        internal static bool Safe(string path,FileAttributes flags,bool allowCloud)
        {
            if((flags&FileAttributes.ReparsePoint)==0)return true;
            if(!allowCloud)return false;
            uint tag=ReparseTag(path);
            return CloudTag(tag)||((flags&FileAttributes.Directory)!=0&&tag==MountPointTag);
        }
    }
}
