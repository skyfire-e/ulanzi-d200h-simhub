using System;
using System.IO;
using System.Linq;
using Vovania.Deck;
using static Tests;

internal static class Storage121Tests
{
    static Layout Doc(int value)=>new Layout{Home="A",Brightness=value,Pages={new Sheet{Id="A",Name="Home"}}};
    static string Rejected(Action operation)
    {
        try{operation();}
        catch(IOException e){return e.Message;}
        throw new Exception("Expected a storage conflict.");
    }
    internal static void Test(string root)
    {
        foreach(bool exists in new[]{false,true})
            foreach(string change in new[]{"replace","delete","lock","both"})
                CancelUpdate(root,exists,change);
        Update120(root);
        ModulePair(root);
        Previous(root);
        Export(root);
        Migrate(root);
        MissingPage(root);
        Console.WriteLine("Recovery copies, source revisions, protected exports, backup directories and Studio page indexes OK.");
    }
    static void CancelUpdate(string root,bool exists,string change)
    {
        var paths=new ProfilePaths(Path.Combine(root,"cancel-"+change+"-"+exists),null);
        string dir=Directory.CreateDirectory(Path.GetDirectoryName(paths.Current)).FullName;
        var original=Doc(31).Bytes();
        var update=Doc(42);
        var external=Doc(53).Bytes();
        File.WriteAllBytes(paths.Current,original);
        if(exists)File.WriteAllBytes(paths.Previous,Doc(64).Bytes());
        var plan=paths.Plan(update,null,null);
        FileStream held=null;
        string message;
        try{
            message=Rejected(()=>plan.Apply(()=>{
                Check(Files.Read(paths.Current).SequenceEqual(update.Bytes())&&Files.Read(paths.Previous).SequenceEqual(original),
                    "both files staged before the DLL operation");
                if(change=="delete")File.Delete(paths.Current);
                else if(change=="lock")held=new FileStream(paths.Current,FileMode.Open,FileAccess.Read,FileShare.None);
                else File.WriteAllBytes(paths.Current,external);
                if(change=="both")File.WriteAllText(paths.Previous,"another edit");
                throw new IOException("Cancelled at the DLL step.");
            }));
        }finally{held?.Dispose();}
        Check(change=="delete"?!File.Exists(paths.Current):
            Files.Read(paths.Current).SequenceEqual(change=="lock"?update.Bytes():external),"respect the external state at rollback: "+change);
        string copy=paths.Previous;
        if(change=="both"){
            Check(File.ReadAllText(paths.Previous)=="another edit","respect a concurrent change to previous as well");
            copy=Directory.GetFiles(dir,"D200H.previous-*.json").Single();
        }
        Check(message.Contains("Cancelled at the DLL step.")&&message.Contains(copy)&&Files.Read(copy).SequenceEqual(original),
            "report and retain the original layout: "+change+" prior backup="+exists);
    }
    static void Update120(string root)
    {
        var paths=new ProfilePaths(Path.Combine(root,"existing-120"),null);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.Current));
        var existing=System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(Doc(71).Bytes())
            .Replace(",\"namesMigrated\":true",""));
        var prior=Doc(62).Bytes();
        File.WriteAllBytes(paths.Current,existing);
        File.WriteAllBytes(paths.Previous,prior);
        var preview=paths.ReadForSetup(paths.Initial,out string current,out string target,out string revision);
        Check(!preview.Bytes().SequenceEqual(existing),"a legacy layout has no migration marker");
        bool installed=false;
        paths.Plan(preview,current,null,target,revision).Apply(()=>installed=true);
        Check(installed&&Files.Read(paths.Current).SequenceEqual(existing)&&Files.Read(paths.Previous).SequenceEqual(prior),
            "updating an unedited 1.2.0 layout must not rotate the previous backup");
        var plan=paths.Plan(preview,current,null,target,revision);
        File.WriteAllBytes(paths.Current,Doc(72).Bytes());
        Rejected(()=>plan.Apply(()=>{}));
        File.WriteAllBytes(paths.Current,existing);
        preview.Brightness=50;
        paths.Plan(preview,current,null,target,revision).Apply(()=>{});
        Check(Layout.Open(paths.Current).Brightness==50&&Files.Read(paths.Previous).SequenceEqual(existing),
            "an actual repair still backs up the old bytes");
    }
    static void ModulePair(string root)
    {
        string target=Path.Combine(root,"module.bin"),backup=target+".previous";
        byte[] old={1},prior={2},update={3};
        File.WriteAllBytes(target,old);
        File.WriteAllBytes(backup,prior);
        var files=new FileSet();
        files.Pair(target,old,update,backup,prior);
        Rejected(()=>files.Apply(()=>throw new IOException("cancel")));
        Check(Files.Read(target).SequenceEqual(old)&&Files.Read(backup).SequenceEqual(prior),"ordinary module rollback restores both files");
        files=new FileSet();
        files.Pair(target,old,update,backup,prior);
        var error=Rejected(()=>files.Apply(()=>{File.Delete(target);throw new IOException("cancel");}));
        Check(!File.Exists(target)&&error.Contains(backup)&&Files.Read(backup).SequenceEqual(old),"module rollback retains the original");
    }
    static void Previous(string root)
    {
        var paths=new ProfilePaths(Path.Combine(root,"restore"),null);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.Current));
        var a=Doc(32).Bytes();
        var b=Doc(43).Bytes().Concat(new byte[]{32,10}).ToArray();
        var c=Doc(54).Bytes();
        File.WriteAllBytes(paths.Current,a);
        File.WriteAllBytes(paths.Previous,b);
        var preview=paths.ReadForSetup(paths.Previous,out string source,out string target,out string revision);
        Check(preview.Brightness==43&&revision==Files.Hash(b),"backup revision uses the exact preview bytes");
        File.WriteAllBytes(paths.Previous,c);
        bool installed=false;
        var error=Rejected(()=>paths.Plan(preview,source,null,target,revision).Apply(()=>installed=true));
        Check(!installed&&error.Contains("reselect")&&Files.Read(paths.Current).SequenceEqual(a)&&Files.Read(paths.Previous).SequenceEqual(c),
            "backup changed after preview: no installation or writes");
        File.WriteAllBytes(paths.Previous,b);
        var plan=paths.Plan(preview,source,null,target,revision);
        File.Delete(paths.Previous);
        Rejected(()=>plan.Apply(()=>installed=true));
        Check(!installed&&!File.Exists(paths.Previous)&&Files.Read(paths.Current).SequenceEqual(a),"deleted source after planning");
        File.WriteAllBytes(paths.Previous,b);
        paths.Plan(preview,source,null,target,revision).Apply(()=>installed=true);
        Check(installed&&Layout.Open(paths.Current).Brightness==43&&Files.Read(paths.Previous).SequenceEqual(a),"unchanged backup restored");
    }
    static void Export(string root)
    {
        var paths=new ProfilePaths(Path.Combine(root,"export"),Path.Combine(root,"local-export"));
        string legacy=Path.Combine(root,"old-desk","layout.json");
        var saved=Doc(33).Bytes();
        var draft=Doc(44).Bytes();
        foreach(string path in new[]{paths.Current,paths.Previous,paths.OldCurrent,paths.OldPrevious,legacy}){
            string dir=Directory.CreateDirectory(Path.GetDirectoryName(path)).FullName;
            string normalized=Path.Combine(dir,".",Path.GetFileName(path).ToUpperInvariant());
            Rejected(()=>paths.Export(normalized,draft,legacy));
            Check(!File.Exists(normalized),"do not create a reserved name on export");
            File.WriteAllBytes(path,saved);
            Rejected(()=>paths.Export(path,draft,legacy));
            Check(Files.Read(path).SequenceEqual(saved),"do not overwrite a saved layout");
        }
        string export=Path.Combine(root,"separate","D200H.json");
        paths.Export(export,saved,legacy);
        paths.Export(export,draft,legacy);
        Check(Files.Read(export).SequenceEqual(draft),"a separate export can be created and updated");
    }
    static void Migrate(string root)
    {
        var paths=new ProfilePaths(Path.Combine(root,"migration"),Path.Combine(root,"migration-data"));
        Directory.CreateDirectory(paths.Previous);
        string marker=Path.Combine(paths.Previous,"marker");
        File.WriteAllText(marker,"keep");
        Directory.CreateDirectory(Path.GetDirectoryName(paths.OldCurrent));
        var old=Doc(34).Bytes();
        var prior=Doc(45).Bytes();
        File.WriteAllBytes(paths.OldCurrent,old);
        File.WriteAllBytes(paths.OldPrevious,prior);
        var preview=paths.ReadForSetup(paths.Initial,out string source,out string target,out string revision);
        paths.Plan(preview,source,null,target,revision).Apply(()=>{});
        string copy=Directory.GetFiles(Path.GetDirectoryName(paths.Current),"D200H.previous-*.json").Single();
        Check(File.ReadAllText(marker)=="keep"&&Files.Read(paths.Current).SequenceEqual(old)&&Files.Read(copy).SequenceEqual(prior)&&
            Files.Read(paths.OldCurrent).SequenceEqual(old)&&Files.Read(paths.OldPrevious).SequenceEqual(prior),
            "a directory occupying the backup name does not prevent migration");
    }
    static void MissingPage(string root)
    {
        string folder=Directory.CreateDirectory(Path.Combine(root,"incomplete.ulanziProfile")).FullName;
        File.WriteAllText(Path.Combine(folder,"manifest.json"),@"{""Name"":""Demo"",""Pages"":{""Current"":""A"",""Pages"":[""A"",""B"",""C""]}}");
        void WritePage(string id,string keys){
            string dir=Directory.CreateDirectory(Path.Combine(folder,"Profiles",id)).FullName;
            File.WriteAllText(Path.Combine(dir,"manifest.json"),"{\"Name\":\""+id+"\",\"Controllers\":[{\"Type\":\"Keypad\",\"Actions\":{"+keys+"}}]}");
        }
        WritePage("A",@"""0_0"":{""Action"":""page.goto"",""ActionParam"":{""Page"":0}},
                        ""1_0"":{""Action"":""page.goto"",""ActionParam"":{""Page"":1}},
                        ""2_0"":{""Action"":""page.goto"",""ActionParam"":{""Page"":2}},
                        ""3_0"":{""Action"":""page.goto"",""ActionParam"":{""PageUUID"":""C""}},
                        ""4_0"":{""Action"":""page.next""}");
        WritePage("C",@"""0_0"":{""Action"":""page.goto"",""ActionParam"":{}},""1_0"":{""Action"":""page.prev""}");
        var importer=new Studio(bytes=>null);
        var doc=importer.Import(folder);
        var a=doc.Pages.Single(p=>p.Name=="A");
        var c=doc.Pages.Single(p=>p.Name=="C");
        var issues=Commands.Problems(doc,null);
        Check(issues.Count==3&&a.Keys[4].Steps.Single().Kind=="unsupported"&&c.Keys[1].Steps.Single().Kind=="unsupported",
            "prev and next do not jump over a missing page");
        var issue=issues.Single(x=>x.Page==a&&x.Slot==1);
        Check(issue.Page==a&&issue.Slot==1&&issue.Step==0&&a.Keys[1].Steps.Single().Kind=="unsupported",
            "a missing Studio page reports an issue at the original button");
        Check(doc.Home==a.Id&&a.Keys[0].Steps.Single().Value==a.Id&&a.Keys[2].Steps.Single().Value==c.Id&&
            a.Keys[3].Steps.Single().Value==c.Id&&c.Keys[0].Steps.Single().Value==a.Id,
            "preserve numeric indexes, UUIDs and the return arrow");
        WritePage("B","");
        doc=importer.Import(folder);
        Check(Commands.Problems(doc,null).Count==0&&doc.Find(doc.Home).Keys[1].Steps.Single().Value==doc.Pages.Single(p=>p.Name=="B").Id,
            "a complete Studio profile resolves the middle page");
    }
}
