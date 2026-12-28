using System;
using System.IO;
using System.Linq;
using Vovania.Deck;
using static Tests;

internal static class Recovery122Tests
{
    static Layout Doc(int value)=>new Layout{Home="A",Brightness=value,Pages={new Sheet{Id="A",Name="Home"}}};
    static byte[] Raw(int value)=>Doc(value).Bytes().Concat(new byte[]{32,10}).ToArray();
    static void Kept(string dir,byte[] content,string message,string description)
    {
        var matches=Directory.GetFiles(dir).Where(path=>Files.Read(path).SequenceEqual(content)).ToList();
        Check(matches.Count==1&&message.Contains("kept at "+matches[0]),description);
    }
    internal static void Test(string root)
    {
        foreach(string change in new[]{"replace","remove","both","backup","normal"}){
            Cancellation(root,change,false);
            Cancellation(root,change,true);
            Installed(root,change,true);
            Installed(root,change,false);
        }
        foreach(string source in new[]{"current","external","previous","brand-new"})
            foreach(string change in new[]{"normal","replace","remove","backup"})
                Unrotated(root,source,change);
        MatchingVersions(root);
        BlockedRecovery(root);
        Console.WriteLine("Recovery: both displaced versions, completed DLL step, layout verification and no-op updates OK.");
    }
    static void Cancellation(string root,string change,bool module)
    {
        string folder=Path.Combine(root,"cancel122-"+change+"-"+module);
        var paths=new ProfilePaths(folder,null);
        string current=module?Path.Combine(folder,"module.bin"):paths.Current;
        string backup=module?current+".previous":paths.Previous;
        string dir=Directory.CreateDirectory(Path.GetDirectoryName(current)).FullName;
        var a=module?new byte[]{1}:Raw(10);
        var b=module?new byte[]{2}:Raw(20);
        var c=module?new byte[]{3}:Raw(30);
        var d=module?new byte[]{4}:Raw(40);
        File.WriteAllBytes(current,a);
        File.WriteAllBytes(backup,b);
        FileSet plan;
        if(module){
            plan=new FileSet();
            plan.Pair(current,a,new byte[]{5},backup,b);
        }else{
            var preview=paths.ReadForSetup(backup,out string source,out string target,out string revision);
            plan=paths.Plan(preview,source,null,target,revision);
        }
        string message;
        try{
            plan.Apply(()=>{
                Check(Files.Read(backup).SequenceEqual(a)&&Files.Read(current).SequenceEqual(module?new byte[]{5}:Doc(20).Bytes()),
                    "both writes preceded cancellation");
                if(change=="replace"||change=="both")File.WriteAllBytes(current,c);
                if(change=="remove")File.Delete(current);
                if(change=="backup"||change=="both")File.WriteAllBytes(backup,d);
                throw new IOException("Cancelled at final step.");
            });
            throw new Exception("Cancelled installation returned success.");
        }catch(IOException ex){message=ex.Message;}
        Check(message.Contains("Cancelled at final step."),"report the original cancellation");
        if(change=="normal"){
            Check(Files.Read(current).SequenceEqual(a)&&Files.Read(backup).SequenceEqual(b)&&Directory.GetFiles(dir).Length==2,
                "ordinary rollback restores both files without extra copies");
            return;
        }
        Check(change=="remove"?!File.Exists(current):Files.Read(current).SequenceEqual(change=="backup"?a:c),
            "rollback respects a deleted or replaced primary");
        Check(Files.Read(backup).SequenceEqual(change=="backup"||change=="both"?d:a),"rollback respects the backup");
        Kept(dir,a,message,"rollback keeps and reports the original primary");
        Kept(dir,b,message,"rollback keeps and reports the displaced previous version");
    }
    static string Deploy(ProfilePaths paths,string source,Layout external,string change,byte[] expected,byte[] backup)
    {
        var doc=paths.ReadForSetup(source,out string managed,out string target,out string revision)??external;
        bool installed=false,cleanup=false;
        string message=null;
        try{
            paths.Install(doc,managed,null,target,revision,()=>{
                Check(Files.Read(paths.Current).SequenceEqual(expected),"actual current bytes before deployment");
                Check(backup==null?!File.Exists(paths.Previous):Files.Read(paths.Previous).SequenceEqual(backup),
                    "actual backup bytes before deployment");
                if(change=="replace"||change=="both")File.WriteAllBytes(paths.Current,Raw(71));
                if(change=="remove")File.Delete(paths.Current);
                if(change=="backup"||change=="both")File.WriteAllBytes(paths.Previous,Raw(72));
                installed=true;
            });
            cleanup=true;
        }catch(PartialInstallException ex){message=ex.Message;}
        Check(installed,"the DLL step completed");
        if(change=="normal"){
            Check(cleanup&&message==null,"cleanup is reached after a verified installation");
            return null;
        }
        Check(!cleanup&&message!=null&&message.Contains("DLL is installed")&&message.Contains("could not verify the layout files")&&message.Contains("before starting SimHub"),
            "a post-deploy conflict is a partial installation without cleanup");
        Check(change=="remove"?!File.Exists(paths.Current):
            Files.Read(paths.Current).SequenceEqual(change=="backup"?expected:Raw(71)),"no post-deploy rollback or lost external layout");
        var finalBackup=change=="backup"||change=="both"?Raw(72):backup;
        Check(finalBackup==null?!File.Exists(paths.Previous):Files.Read(paths.Previous).SequenceEqual(finalBackup),
            "no post-deploy rollback or lost external backup");
        return message;
    }
    static void Installed(string root,string change,bool restore)
    {
        var paths=new ProfilePaths(Path.Combine(root,"installed-"+restore+"-"+change),null);
        string dir=Directory.CreateDirectory(Path.GetDirectoryName(paths.Current)).FullName;
        byte[] a=Raw(11),b=Raw(22);
        File.WriteAllBytes(paths.Current,a);
        File.WriteAllBytes(paths.Previous,b);
        var incoming=Doc(33);
        var expected=restore?Doc(22).Bytes():incoming.Bytes();
        string message=Deploy(paths,restore?paths.Previous:null,incoming,change,expected,a);
        if(change=="normal"){
            Check(Directory.GetFiles(dir).Length==2&&Files.Read(paths.Current).SequenceEqual(expected)&&
                Files.Read(paths.Previous).SequenceEqual(a),"a verified update keeps the normal pair");
            return;
        }
        Kept(dir,a,message,"post-deploy recovery preserves the original");
        Kept(dir,b,message,"post-deploy recovery preserves the exact original backup");
        Kept(dir,expected,message,"post-deploy recovery preserves the selected layout");
    }
    static void Unrotated(string root,string source,string change)
    {
        bool fresh=source=="brand-new",previous=source=="previous";
        var paths=new ProfilePaths(Path.Combine(root,"unrotated-"+source+"-"+change),null);
        string dir=Directory.CreateDirectory(Path.GetDirectoryName(paths.Current)).FullName;
        var raw=Doc(12).Bytes();
        if(source=="current"){
            var utf8=System.Text.Encoding.UTF8;
            raw=utf8.GetBytes(utf8.GetString(raw).Replace(",\"namesMigrated\":true",""));
            Check(!raw.SequenceEqual(Doc(12).Bytes()),"the existing layout predates the migration marker");
        }
        var prior=Raw(23);
        if(!fresh&&!previous)File.WriteAllBytes(paths.Current,raw);
        if(!fresh)File.WriteAllBytes(paths.Previous,prior);
        string selected=previous?paths.Previous:source=="current"?paths.Current:null;
        var incoming=Doc(12);
        if(source=="external"){
            selected=Path.Combine(root,"external-"+change+".json");
            File.WriteAllBytes(selected,raw);
            incoming=new Studio(bytes=>null).Import(selected);
        }
        var expected=previous?Doc(23).Bytes():raw;
        string message=Deploy(paths,selected,incoming,change,expected,fresh?null:prior);
        if(source=="external")Check(Files.Read(selected).SequenceEqual(raw),"keep the external source untouched");
        if(change=="normal"){
            Check(Directory.GetFiles(dir).Length==(fresh?1:2)&&Files.Read(paths.Current).SequenceEqual(expected),
                "install without rotating an unchanged or absent layout: "+source);
            return;
        }
        Kept(dir,expected,message,"preserve the actual intended bytes even without a planned write: "+source);
        if(!fresh)Kept(dir,prior,message,"preserve the untouched backup: "+source);
    }
    static void MatchingVersions(string root)
    {
        var paths=new ProfilePaths(Path.Combine(root,"matching122"),null);
        string dir=Directory.CreateDirectory(Path.GetDirectoryName(paths.Current)).FullName;
        var a=Doc(14).Bytes();
        var b=Doc(24).Bytes();
        File.WriteAllBytes(paths.Current,a);
        File.WriteAllBytes(paths.Previous,b);
        string message=Deploy(paths,paths.Previous,null,"replace",b,a);
        Kept(dir,a,message,"the original was already present");
        Kept(dir,b,message,"the requested layout and previous copy need just one recovery file");
        Check(Directory.GetFiles(dir).Length==3,"no duplicate recovery copies");
    }
    static void BlockedRecovery(string root)
    {
        var paths=new ProfilePaths(Path.Combine(root,"blocked122"),null);
        string dir=Directory.CreateDirectory(Path.GetDirectoryName(paths.Current)).FullName;
        string moved=dir+"-moved";
        try{
            paths.Install(Doc(18),null,null,"missing",null,()=>{
                Directory.Move(dir,moved);
                File.WriteAllText(dir,"external file");
            });
            throw new Exception("Unavailable layout folder reported success.");
        }catch(PartialInstallException ex){
            Check(ex.Message.Contains("Could not save")&&!ex.Message.Contains("kept at")&&File.ReadAllText(dir)=="external file"&&
                Layout.Open(Path.Combine(moved,"D200H.json")).Brightness==18,"report failed recovery without claiming a copy exists");
        }
    }
}
