using System;
using System.IO;
using System.Threading;
using System.Linq;
using System.Text;
using System.IO.Compression;
using System.Collections.Generic;
using Vovania.Deck;
using static Tests;
using static BehaviorTests;

internal static class StorageTests
{
    internal static void Test(Layout source,string[] args)
    {
        string dir=Path.Combine("build","checks-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            var l=source.Copy();l.Brightness=55;
            var before=source.Bytes();var after=l.Bytes();
            string file=Path.Combine(dir,"D200H.json"),backup=Path.Combine(dir,"D200H.previous.json"),other=Path.Combine(dir,"helper.bin");
            var backupDoc=source.Copy();backupDoc.Brightness=44;
            byte[] firstBackup=backupDoc.Bytes();
            File.WriteAllBytes(file,before);File.WriteAllBytes(backup,firstBackup);
            var set=new FileSet();
            set.Profile(l,file,backup);set.Schedule(other,new byte[]{1,2});
            bool saw=false;
            Fails(()=>set.Apply(()=>{
                saw=File.ReadAllBytes(file).SequenceEqual(after)&&File.ReadAllBytes(backup).SequenceEqual(before)&&File.Exists(other);
                throw new UnauthorizedAccessException("simulated UAC cancellation");
            }));
            Check(saw&&File.ReadAllBytes(file).SequenceEqual(before)&&File.ReadAllBytes(backup).SequenceEqual(firstBackup)&&!File.Exists(other),"rollback");
            set=new FileSet();set.Profile(l,file,backup);set.Apply(()=>{});
            Check(File.ReadAllBytes(file).SequenceEqual(after)&&File.ReadAllBytes(backup).SequenceEqual(before),"update");
            var imp=new Studio(b=>null);
            Check(imp.Import(file).Brightness==55,"brightness survives backup");
            set=new FileSet();set.Profile(l,file,backup);set.Apply(()=>{});
            Check(File.ReadAllBytes(backup).SequenceEqual(before),"no-op preserves backup");
            set=new FileSet();set.Profile(source,file,backup);File.WriteAllText(file,"changed");
            Fails(()=>set.Apply(()=>{}));
            Check(File.ReadAllText(file)=="changed"&&File.ReadAllBytes(backup).SequenceEqual(before),"do not clobber concurrently changed files");
            set=new FileSet();set.Profile(l,file,backup);set.Apply(()=>{});
            Check(File.ReadAllText(Directory.GetFiles(dir,"D200H.unreadable-*").Single())=="changed","malformed preserved");
            set=new FileSet();set.Profile(source,file,backup,x=>throw new InvalidDataException("bad picture"));
            set.Apply(()=>{});
            Check(Directory.GetFiles(dir,"D200H.unreadable-*").Length==2&&File.ReadAllBytes(backup).SequenceEqual(before),"ill-formed PNG backup");
            using(var f=new FileStream(file,FileMode.Create))f.SetLength(Files.Limit+25L);
            set=new FileSet();set.Profile(l,file,backup);Fails(()=>set.Apply(()=>throw new IOException()));
            Check(new FileInfo(file).Length==Files.Limit+25L,"large rollback");
            set=new FileSet();set.Profile(l,file,backup);set.Apply(()=>{});
            Check(Directory.GetFiles(dir,"D200H.unreadable-*").Any(p=>new FileInfo(p).Length==Files.Limit+25L),"large kept");
            Check(File.ReadAllBytes(file).SequenceEqual(after),"large replaced");
            File.WriteAllText(backup,"unrelated");
            set=new FileSet();set.Profile(source,file,backup);set.Apply(()=>{});
            Check(File.ReadAllText(backup)=="unrelated"&&File.ReadAllBytes(
                Directory.GetFiles(dir,"D200H.previous-*.json").Single()).SequenceEqual(after),"keep unrelated backup");
            Fails(()=>Files.Atomic(other,new byte[]{1,2},replaceExisting:false,
                beforeCommit:()=>File.WriteAllText(other,"synced externally")));
            Check(File.ReadAllText(other)=="synced externally","create without replacing an external file");
            File.Delete(other);
            Fails(()=>Files.Atomic(other,new byte[]{2,3},replaceExisting:true));
            Check(!File.Exists(other)&&Directory.GetFiles(dir,"*.tmp").Length==0,"missing file on replace, clean temp");
            set=new FileSet();set.Schedule(other,new byte[]{4,5});
            Fails(()=>set.Apply(()=>{File.WriteAllBytes(other,new byte[]{6});throw new IOException();}));
            Check(File.ReadAllBytes(other).Single()==6,"do not roll back third party change");
            string outside=Path.Combine(dir,"outside");
            string archive=Path.Combine(dir,"bad.ulanziDeckProfile");
            using(var z=new ZipArchive(File.Create(archive),ZipArchiveMode.Create)){
                z.CreateEntry("../outside");
            }
            Fails(()=>imp.Import(archive));Check(!File.Exists(outside),"path traversal");
            Check(StudioSource.Clean("file:bad")==""&&StudioSource.Clean("/test")==""&&StudioSource.Clean(@"a\..\escape")=="","invalid relpaths");
            var duplicate=source.Copy();duplicate.Pages[1].Id=duplicate.Pages[0].Id;
            Fails(()=>duplicate.Bytes());
            var invalid=source.Copy();invalid.Pages[1].Keys[0].Icon="AA==";
            Fails(()=>invalid.Bytes());
            var copy=source.Pages[0].Duplicate("copy");
            copy.Keys[1].Steps.Clear();Check(source.Pages[0].Keys[1].Steps.Count==9,"deep copy");
            FreshInstall(source,Path.GetFullPath(dir));
            Migration(source,Path.GetFullPath(dir));
            if(args.Length>0&&args[0]!="--studio")Original(dir,args[0],source);
            StudioDiscovery(Path.GetFullPath(dir));
            Storage121Tests.Test(Path.GetFullPath(dir));
            Recovery122Tests.Test(Path.GetFullPath(dir));
            if(args.Length>1){
                var example=imp.Import(args[1]);
                Check(example.Pages.Count>0 && example.Pages.All(p=>p.Keys.Length==13),"second profile");
                Console.WriteLine("Additional Windows example · "+example.Pages.Count+" pages; "+example.Used+" assigned; "+example.Hotkeys+" keyboard actions");
            }
            Console.WriteLine("Storage: save/rollback, concurrent edits, oversized/corrupt, unrelated backup, traversal, duplicates OK.");
        }finally{Directory.Delete(dir,true);}
    }
    static void StudioDiscovery(string root)
    {
        string Profile(string appData){
            var folder=Directory.CreateDirectory(Path.Combine(appData,"UlanziDeck","ProfilesV2","same.ulanziProfile")).FullName;
            File.WriteAllText(Path.Combine(folder,"manifest.json"),@"{""Name"":""Vovania"",""Device"":{""Model"":""D200H""}}");
            return folder;
        }
        string local=Path.Combine(root,"studio-local"),roaming=Path.Combine(root,"studio-roaming");
        string first=Profile(local),second=Profile(roaming);
        var choices=Studio.Folders(roaming,local,Path.Combine(local,".")).Select(Path.GetFullPath).ToArray();
        Check(choices.SequenceEqual(new[]{first,second})&&choices.All(p=>Studio.DisplayName(p)=="Vovania"),
            "two independent Studio folders survive matching names and identical manifests");
        var profiles=choices.Select(p=>new KeyValuePair<string,string>(Studio.DisplayName(p),p)).ToArray();
        var names=Studio.MenuLabels(profiles).ToArray();
        Check(names.Length==2&&names[0].Key!=names[1].Key&&names.All(n=>n.Key.Contains(n.Value)),
            "Setup and editor disambiguate independent profiles using their paths");
        Check(Studio.MenuLabels(profiles.Take(1)).Single().Key=="Studio · Vovania","short label for a single source");
        string alias=Path.Combine(root,"studio-third","renamed.ulanziProfile");
        var candidates=new[]{alias,second,first};
        var unique=Studio.UniqueFolders(candidates,p=>p==second?"folder-b":"folder-a");
        Check(unique.SequenceEqual(new[]{first,second}),"choose one stable source for a shared Studio folder");
        var unresolved=Studio.UniqueFolders(candidates,p=>throw new IOException("No directory metadata"));
        Check(unresolved.SequenceEqual(new[]{first,second,alias}),"unknown folder identities must not hide a distinct profile");
    }
    static void FreshInstall(Layout preset,string dir)
    {
        var clean=Path.Combine(dir,"clean Windows profile");
        var paths=new ProfilePaths(Path.Combine(clean,"Documents"),Path.Combine(clean,"AppData"));
        Check(paths.Initial==null&&!Directory.Exists(clean),"fresh profile has no settings");
        string missing=ProfilePaths.Revision(paths.Current);
        bool readyToCopy=false;
        var plan=paths.Plan(preset,null,null,missing);
        Fails(()=>plan.Apply(()=>{
            readyToCopy=File.Exists(paths.Current);
            throw new IOException("DLL copy cancelled");
        }));
        Check(readyToCopy&&!File.Exists(paths.Current)&&!File.Exists(paths.Previous),"fresh install cancellation");
        paths.Plan(preset,null,null,missing).Apply(()=>{});
        Check(paths.Initial==paths.Current&&Layout.Open(paths.Current).Bytes().SequenceEqual(preset.Bytes())&&
            !File.Exists(paths.Previous),"fresh install creates the built-in layout");

        var personal=Layout.Open(paths.Current);
        personal.Brightness=49;
        paths.Plan(personal,paths.Current,null,ProfilePaths.Revision(paths.Current)).Apply(()=>{});
        var saved=Files.Read(paths.Current);
        var backup=Files.Read(paths.Previous);
        paths.Plan(Layout.Open(paths.Initial),paths.Initial,null,ProfilePaths.Revision(paths.Current)).Apply(()=>{});
        Check(Files.Read(paths.Current).SequenceEqual(saved)&&Files.Read(paths.Previous).SequenceEqual(backup),
            "plugin update preserves the current layout and backup");
        Console.WriteLine("Fresh install, cancellation and repeated install preserve the expected layouts.");
    }
    static void Migration(Layout source,string dir)
    {
        Fails(()=>new ProfilePaths("",dir));Fails(()=>new ProfilePaths("relative",dir));
        Check(DocumentEntry.CloudTag(0x9000001a)&&DocumentEntry.CloudTag(0x9000f01a)&&
            !DocumentEntry.CloudTag(0xa000000c)&&!DocumentEntry.CloudTag(0xa0000003),"cloud documents only");
        string docs=Path.Combine(dir,"Мой диск","Документы"),root=Path.Combine(docs,"SimHub");
        var paths=new ProfilePaths(docs,Path.Combine(dir,"Local"));
        Check(paths.Initial==null&&paths.Current==Path.Combine(root,"D200H.json")&&
            paths.Previous==Path.Combine(root,"D200H.previous.json"),"redirected Documents");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root,"other.json"),"personal");
        Directory.CreateDirectory(Path.GetDirectoryName(paths.OldCurrent));
        var v1=source.Copy();v1.Brightness=31;v1.PublishInputs=true;
        var serialized=Encoding.UTF8.GetString(v1.Bytes()).Insert(1,
            "\"firePage\":\"old\",\"fireSlot\":1,\"fireDisabled\":false,\"simHub\":\"old.exe\",");
        File.WriteAllText(paths.OldCurrent,serialized);
        byte[] oldBefore=Files.Read(paths.OldCurrent),oldBackup=source.Bytes();
        File.WriteAllBytes(paths.OldPrevious,oldBackup);
        Check(paths.Initial==paths.OldCurrent&&paths.FromOld(paths.Initial),"old first on upgrade");
        string rev=Files.Hash(oldBefore),missing=ProfilePaths.Revision(paths.Current);
        Layout incoming=Layout.Open(paths.Initial);
        Check(incoming.Bytes().SequenceEqual(v1.Bytes()),"old desktop settings ignored, macros unchanged");
        var plan=paths.Plan(incoming,paths.OldCurrent,null,missing,rev);
        File.WriteAllBytes(paths.OldCurrent,oldBackup);
        Fails(()=>plan.Apply(()=>{}));
        Check(!File.Exists(paths.Current)&&!File.Exists(paths.Previous),"changed while upgrading");
        File.WriteAllBytes(paths.OldCurrent,oldBefore);
        plan=paths.Plan(incoming,paths.OldCurrent,null,missing,rev);
        Fails(()=>plan.Apply(()=>throw new IOException("cancelled")));
        Check(!File.Exists(paths.Current)&&!File.Exists(paths.Previous),"cancel upgrade");
        File.WriteAllText(paths.OldPrevious,"broken");
        plan=paths.Plan(incoming,paths.OldCurrent,null,missing,rev);
        bool skipped=false;
        Fails(()=>plan.Apply(()=>{skipped=File.Exists(paths.Current)&&!File.Exists(paths.Previous);throw new IOException();}));
        Check(skipped&&File.ReadAllText(paths.OldPrevious)=="broken","damaged old backup skipped");
        File.WriteAllBytes(paths.OldPrevious,oldBackup);
        paths.Plan(incoming,paths.OldCurrent,null,missing,rev).Apply(()=>{});
        Check(File.ReadAllBytes(paths.Current).SequenceEqual(v1.Bytes())&&File.ReadAllBytes(paths.Previous).SequenceEqual(oldBackup)
            &&File.ReadAllBytes(paths.OldCurrent).SequenceEqual(oldBefore)&&File.ReadAllBytes(paths.OldPrevious).SequenceEqual(oldBackup),
            "migrated current and backup, old data intact");
        Check(Directory.GetFiles(root).Length==3&&Directory.GetDirectories(root).Length==0&&
            File.ReadAllText(Path.Combine(root,"other.json"))=="personal","no nested folder or other assets");
        File.WriteAllBytes(paths.OldCurrent,oldBackup);
        Check(paths.IsCurrent(paths.Initial),"Documents take precedence on repeated install");
        Fails(()=>paths.Plan(source,paths.OldCurrent,null));
        Fails(()=>paths.Plan(source,null,null,missing).Apply(()=>{}));
        var reread=Layout.Open(paths.Initial);
        string previous=ProfilePaths.Revision(paths.Current);
        plan=paths.Plan(reread,paths.Current,null,previous);
        File.WriteAllBytes(paths.Current,oldBackup);
        Fails(()=>plan.Apply(()=>{}));
        Check(File.ReadAllBytes(paths.Current).SequenceEqual(oldBackup),"stale unchanged-profile install rejected");
        Console.WriteLine("Migration: v1.0 -> redirected Documents/SimHub/D200H.json, images, macro, backup, rollback and cloud conflicts OK.");
    }
    static void Original(string dir,string original,Layout preset){
        var bytes=File.ReadAllBytes(original);
        int start=Array.IndexOf(bytes,(byte)'P',0,Math.Min(24,bytes.Length));
        var payload=bytes.Skip(start).ToArray();
        var imp=new Studio(b=>throw new InvalidDataException("unknown artwork"));
        string file=Path.Combine(dir,"test.ulanziDeckProfile");
        foreach(var pre in new[]{"","#Version: 2\r\n","#Version: 2\n"}){
            File.WriteAllBytes(file,Encoding.ASCII.GetBytes(pre).Concat(payload).ToArray());
            Check(imp.Import(file).Bytes().SequenceEqual(preset.Bytes()),"ZIP prefix");
        }
        // Recreate only the manifest and image files in an isolated disposable
        // directory. Archive names go through independent containment checks.
        using(var z=new ZipArchive(new MemoryStream(payload),ZipArchiveMode.Read)){
            foreach(var entry in z.Entries){
                string relative=entry.FullName.Replace('\\','/');
                if(!(relative.EndsWith("manifest.json")||Studio.ImageFile(relative)))continue;
                Check(!relative.StartsWith("/")&&!relative.Contains(':')&&!relative.Split('/').Any(s=>s==".."||s=="."||s==""),"fixture path");
                string target=Path.GetFullPath(Path.Combine(dir,relative));
                Check(target.StartsWith(Path.GetFullPath(dir)+Path.DirectorySeparatorChar,StringComparison.Ordinal),"containment");
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using(var s=entry.Open())File.WriteAllBytes(target,Files.Read(s,Files.PictureLimit));
            }
        }
        var folder=Directory.GetDirectories(dir,"*.ulanziProfile",SearchOption.AllDirectories).Single();
        Check(Studio.DisplayName(folder)=="Vovania"&&imp.Import(folder).Bytes().SequenceEqual(preset.Bytes()),"Studio live layout");
        Console.WriteLine("ZIP, LF, CRLF and live Studio folder all reproduce the entire saved profile.");
    }
}
