using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace Vovania.Deck
{
    // Raised only after the DLL step has returned successfully. The caller
    // must keep the module installed and skip any post-install cleanup.
    internal sealed class PartialInstallException : IOException
    {
        internal PartialInstallException(string detail):base(
            "The plugin DLL is installed, but Setup could not verify the layout files.\r\n"+
            "Check the paths below before starting SimHub. Use Choose layout to review any saved copies.\r\n"+detail){}
    }

    // Write user files before the protected DLL. If access to the install
    // folder is denied or cancelled, revert only files still in our state.
    internal sealed class FileSet
    {
        sealed class Item
        {
            internal string Target;
            internal byte[] Before,After;
            internal string Backup;
            internal Item Primary;
            internal bool RetainedBackup;
            internal string OversizeBackup;
            internal long LargeLength;
            internal DateTime LargeTime;
        }
        readonly List<Item> pending=new List<Item>();
        readonly List<Item> changed=new List<Item>();
        readonly List<Item> retained=new List<Item>();
        readonly List<Action> checks=new List<Action>();
        readonly bool userDocuments;
        internal FileSet(bool userDocuments=false){this.userDocuments=userDocuments;}
        internal void Require(Action check){checks.Add(check);}
        static string RecoveryName(string path)=>Path.Combine(Path.GetDirectoryName(path),
            Path.GetFileNameWithoutExtension(path)+".unreadable-"+Guid.NewGuid().ToString("N")+".json");
        internal static string AlternateName(string path,string tag="")=>Path.Combine(Path.GetDirectoryName(path),
            Path.GetFileNameWithoutExtension(path)+tag+"-"+Guid.NewGuid().ToString("N")+Path.GetExtension(path));
        void Keep(string path,byte[] data,bool backup=false)=>
            retained.Add(new Item{Target=path,Before=data,After=data,RetainedBackup=backup});
        void Add(Item item)
        {
            if(pending.Any(e=>string.Equals(e.Target,item.Target,StringComparison.OrdinalIgnoreCase)))
                throw new IOException("The installation path appears twice.");
            pending.Add(item);
        }
        internal void Schedule(string path,byte[] content,Func<byte[],bool> allowExisting=null)
        {
            byte[] existing=null;
            if(File.Exists(path)){
                if(!Files.IsFile(path,userDocuments))throw new IOException("The destination file is a link.");
                existing=Files.Read(path);
                if(existing.SequenceEqual(content)){Keep(path,existing);return;}
                if(allowExisting!=null&&!allowExisting(existing))
                    throw new IOException("The folder already contains a different file named "+Path.GetFileName(path)+". That file was kept.");
            }
            Add(new Item{Target=path,Before=existing,After=content});
        }
        internal void Pair(string path,byte[] before,byte[] after,string backup,byte[] prior)
        {
            var primary=new Item{Target=path,Before=before,After=after,Backup=backup};
            if(prior==null||!prior.SequenceEqual(before))
                Add(new Item{Target=backup,Before=prior,After=before,Primary=primary});
            Add(primary);
        }
        internal void Profile(Layout l,string path,string backup,Action<Layout> validate=null)=>Profile(l.Bytes(),path,backup,validate);
        internal void Profile(byte[] data,string path,string backup,Action<Layout> validate=null,bool keepEquivalent=false)
        {
            if(File.Exists(path)){
                if(!Files.IsFile(path,userDocuments))throw new IOException("The layout file is a link.");
                var previous=new FileInfo(path);
                if(previous.Length>Files.Limit){
                    // File.Replace can preserve a too-large file as-is without
                    // bringing its unbounded contents into the installer.
                    Add(new Item{Target=path,After=data,LargeLength=previous.Length,LargeTime=previous.LastWriteTimeUtc,
                        OversizeBackup=RecoveryName(path)});
                    return;
                }
                var old=Files.Read(path);
                if(old.SequenceEqual(data)){Keep(path,old);return;}
                try{
                    var previousDoc=Layout.Read(old);validate?.Invoke(previousDoc);
                    // A DLL-only update must not rotate a valid backup just
                    // because a newer serializer adds defaults or a marker.
                    if(keepEquivalent&&previousDoc.Bytes().SequenceEqual(data)){Keep(path,old);return;}
                }
                catch{backup=RecoveryName(path);}
                byte[] prior=null;
                if(File.Exists(backup)||Directory.Exists(backup)){
                    try{
                        if(!Files.IsFile(backup,userDocuments))throw new IOException();
                        prior=Files.Read(backup);
                        var previousDoc=Layout.Read(prior);validate?.Invoke(previousDoc);
                    }catch(Exception){
                        // Keep unrelated files occupying the normal backup name.
                        prior=null;
                        backup=AlternateName(backup);
                    }
                }
                Pair(path,old,data,backup,prior);
            }else Schedule(path,data,b=>false);
        }
        bool Unchanged(string path,byte[] bytes){
            if(bytes==null)return !File.Exists(path)&&!Directory.Exists(path);
            if(!Files.IsFile(path,userDocuments))return false;
            // Recovery may compare several versions against the same large
            // layout. Repeated reads must not allocate another 64 MB per probe.
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(file.Length!=bytes.Length)return false;
                var block=new byte[Math.Min(32768,bytes.Length)];
                for(int offset=0;offset<bytes.Length;){
                    int count=file.Read(block,0,Math.Min(block.Length,bytes.Length-offset));
                    if(count==0)return false;
                    for(int i=0;i<count;i++)if(block[i]!=bytes[offset++])return false;
                }
                return file.ReadByte()==-1;
            }
        }
        bool SameLarge(Item e,string path)
        {
            var current=new FileInfo(path);
            return Files.IsFile(path,userDocuments)&&current.Length==e.LargeLength&&current.LastWriteTimeUtc==e.LargeTime;
        }
        bool Original(Item e,string path)=>e.OversizeBackup!=null?SameLarge(e,path):Unchanged(path,e.Before);
        void CheckTarget(Item e)
        {
            if(!Original(e,e.Target)||(e.OversizeBackup!=null&&!Unchanged(e.OversizeBackup,null))||
                (e.Primary!=null&&!Original(e.Primary,e.Primary.Target))||
                (e.Backup!=null&&!Original(e,e.Backup)))
                throw new IOException("Files changed during the write. Reopen the layout.");
        }
        void Restore(Item e)
        {
            if(Original(e,e.Target))return;
            void CheckRestore(){
                if(!Unchanged(e.Target,e.After)||(e.Primary!=null&&!Original(e.Primary,e.Primary.Target)))
                    throw new IOException("The file changed during rollback.");
            }
            CheckRestore();
            if(e.OversizeBackup!=null){
                if(!Original(e,e.OversizeBackup))throw new IOException("The recovery file changed.");
                File.Replace(e.OversizeBackup,e.Target,null);
            }else if(e.Before!=null)Files.Atomic(e.Target,e.Before,allowCloud:userDocuments,
                replaceExisting:true,beforeCommit:CheckRestore);
            else File.Delete(e.Target);
            if(!Original(e,e.Target))throw new IOException("Could not verify the restored file.");
        }
        bool Verified(Item e,string path)
        {
            try{return Original(e,path);}
            catch(Exception){return false;}
        }
        bool Matches(string path,byte[] content)
        {
            try{return Unchanged(path,content);}
            catch(Exception){return false;}
        }
        string Preserve(List<Item> items,bool includePlanned)
        {
            var paths=items.SelectMany(e=>new[]{e.Target,e.Backup,e.OversizeBackup}).Where(p=>p!=null).Distinct().ToList();
            var reported=new List<byte[]>();
            var details=new List<string>();
            void Save(string role,byte[] data,string template,string tag){
                if(data==null||reported.Any(bytes=>bytes.SequenceEqual(data)))return;
                string path=paths.FirstOrDefault(p=>Matches(p,data));
                if(path==null){
                    try{
                        path=AlternateName(template,tag);
                        Files.Atomic(path,data,allowCloud:userDocuments,replaceExisting:false);
                        if(!Matches(path,data))throw new IOException("The copy could not be verified.");
                    }catch(Exception ex){
                        details.Add("Could not save "+role.ToLowerInvariant()+" at "+(path??template)+". "+ex.Message);
                        return;
                    }
                }
                reported.Add(data);
                details.Add(role+" kept at "+path);
            }
            foreach(var e in items.Where(x=>x.Primary==null&&!x.RetainedBackup)){
                if(e.OversizeBackup!=null){
                    string path=Verified(e,e.Target)?e.Target:e.OversizeBackup;
                    details.Add((Verified(e,path)?"Original file kept at ":"Could not verify the original file at ")+path);
                }else Save("Original file",e.Before,e.Backup??e.Target,"");
            }
            foreach(var e in items.Where(x=>x.Primary!=null||x.RetainedBackup))
                Save("Previous copy",e.Before,e.Target,".recovered");
            if(includePlanned){
                foreach(var e in items)
                    Save("Planned layout",e.After,e.Target,".requested");
            }
            return string.Join("\r\n",details);
        }
        void Rollback(Exception error,bool reachedLastStep)
        {
            var failed=new HashSet<string>();
            for(int i=changed.Count-1;i>=0;i--){
                var e=changed[i];
                // Never rotate away the last copy until the primary is back.
                if(e.Primary!=null&&!Verified(e.Primary,e.Primary.Target))continue;
                try{Restore(e);}catch(Exception){failed.Add(e.Target);}
            }
            // The primary may not even have committed. Include its paired
            // backup if a concurrent edit interrupted us between the writes.
            var originals=changed.Concat(changed.Select(x=>x.Primary).Where(x=>x!=null)).Distinct().ToList();
            if(reachedLastStep)originals.AddRange(retained);
            foreach(var e in originals)if(!Verified(e,e.Target))failed.Add(e.Target);
            if(failed.Count>0)throw new IOException(error.Message+"\r\nCould not restore files\r\n"+string.Join("\r\n",failed)+
                "\r\n"+Preserve(originals,false));
        }
        internal void Apply(Action lastStep)
        {
            bool reachedLastStep=false;
            try{
                foreach(var check in checks)check();
                foreach(var e in retained)CheckTarget(e);
                foreach(var e in pending){
                    CheckTarget(e);
                    Files.Atomic(e.Target,e.After,e.OversizeBackup,userDocuments,
                        e.Before!=null||e.OversizeBackup!=null,()=>CheckTarget(e));
                    changed.Add(e);
                    if(!Unchanged(e.Target,e.After))throw new IOException("The saved contents do not match for "+Path.GetFileName(e.Target)+".");
                }
                reachedLastStep=true;
                lastStep();
            }catch(Exception error){
                Rollback(error,reachedLastStep);
                throw;
            }
        }
        internal void Install(Action deploy,string previous,bool restoring)
        {
            // A DLL-only update or a restore into an empty folder may leave
            // previous untouched. Capture its raw bytes, not a reserialization.
            if(!pending.Concat(retained).Any(e=>e.Target==previous||e.Backup==previous)){
                try{
                    if(Files.IsFile(previous,true)){
                        var raw=Files.Read(previous);
                        if(!restoring)Layout.Read(raw);
                        Keep(previous,raw,true);
                    }else if(!File.Exists(previous)&&!Directory.Exists(previous))Keep(previous,null,true);
                }catch(Exception)when(!restoring){
                    // An unrelated or unreadable file occupying the backup
                    // name is outside this installation's write set.
                }
            }
            Apply(deploy);

            // Deploy has committed. A sync conflict now requires recovery
            // copies and a warning, never rollback of either transaction.
            var items=pending.Concat(retained).ToList();
            var conflicts=new HashSet<string>();
            foreach(var e in items){
                if(!Matches(e.Target,e.After))conflicts.Add(e.Target);
                if(e.Backup!=null&&!items.Any(x=>x.Primary==e)&&!Verified(e,e.Backup))conflicts.Add(e.Backup);
                if(e.OversizeBackup!=null&&!Verified(e,e.OversizeBackup))conflicts.Add(e.OversizeBackup);
            }
            if(conflicts.Count>0)throw new PartialInstallException(
                "Changed or inaccessible files\r\n"+string.Join("\r\n",conflicts)+"\r\n"+Preserve(items,true));
        }
    }
}
