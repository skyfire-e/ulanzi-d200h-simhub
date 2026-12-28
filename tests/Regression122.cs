using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Vovania.Deck;
using static Tests;
using static BehaviorTests;

internal static class Regression122
{
    internal static void Test(Layout source){
        SdkContract();
        EarlyEcho(source);
        DelayedStart(source);
        StalledInput(source);
        RetryDuringStall(source);
        CloseDuringStall(source);
        CloseWithStalledRelease(source);
        SameInput(source);
        StudioFiles(source,false);
        StudioFiles(source,true);
        Console.WriteLine("SDK checks, early repeats, delayed macros, independent releases, Studio image identity and explicit home OK.");
    }
    static void SdkContract(){
        const string host="SimHub.Plugins.PluginManager",marker="SimHub.Plugins.IInputPlugin";
        Func<string,int,bool> any=(name,arity)=>true;
        var supported=SdkCheck.Inspect(type=>any);
        supported.Require();
        Check(!supported.Blocked&&supported.Message=="","compatible SDK");
        var unknown=SdkCheck.Inspect(type=>{
            if(type==marker)throw new FileLoadException();
            return any;
        });
        unknown.Require();
        Check(!unknown.Blocked&&unknown.Message!="","unavailable dependency is a warning");
        var missing=SdkCheck.Inspect(type=>type==marker?null:any);
        Check(missing.Blocked&&missing.Message.Contains("IInputPlugin"),"missing input interface");
        var wrongArity=SdkCheck.Inspect(type=>{
            if(type==marker)throw new TypeLoadException();
            if(type!=host)return any;
            return (name,arity)=>name!="TriggerInputRelease"||arity!=2;
        });
        bool prevented=false;
        try{wrongArity.Require();}catch(IOException){prevented=true;}
        Check(wrongArity.Blocked&&prevented&&wrongArity.Message.Contains("TriggerInputRelease"),
            "a known missing method takes precedence over an unresolved dependency");
    }
    static void EarlyEcho(Layout source){
        var l=source.Copy();l.PublishInputs=true;l.Pages[0].Keys[2].Confirm=true;
        var panel=new Simulator();
        using(var engine=new Engine(panel,l)){
            engine.Start();Until(()=>engine.Ready,"short echo test");
            panel.queue.Add(PacketTests.Key(2));
            Until(()=>engine.Pressed(2),"first down with missing up");
            Thread.Sleep(110);
            panel.queue.Add(PacketTests.Key(2,true,2));Until(()=>engine.Snapshot().Duplicates==1,"possible second down");
            Thread.Sleep(735);
            panel.queue.Add(PacketTests.Key(2,false));
            Until(()=>engine.Snapshot().UsbReleases==1&&engine.Snapshot().Pending==0,"ambiguous release");
            Check(panel.events.IsEmpty&&engine.Snapshot().Skipped==1,"an early second down must not inherit the first hold duration");
            panel.queue.Add(PacketTests.Key(2));panel.queue.Add(PacketTests.Key(2,true,2));
            Until(()=>engine.Snapshot().Duplicates==2,"ordinary echo");
            Thread.Sleep(885);panel.queue.Add(PacketTests.Key(2,false));
            Until(()=>engine.Snapshot().InputUp==1&&panel.presses==1,"one deliberate confirmed tap");
        }
    }
    static void DelayedStart(Layout source){
        var l=source.Copy();l.PublishInputs=false;
        var k=l.Pages[0].Keys;
        Op Keys()=>new Op{Kind="keys",Value="Shift+F6"};
        Op Wait(int delay)=>new Op{Kind="wait",Value=delay.ToString()};
        k[0].Steps=new List<Op>{Keys(),Wait(0)};
        k[1].Steps=new List<Op>{new Op{Kind="app",Value=@"C:\Test\launcher.exe"},Wait(0)};
        k[2].Steps=new List<Op>{Wait(570),Keys(),Wait(570),Keys()};
        k[3].Steps=new List<Op>{new Op{Kind="page",Value=l.Home},Keys()};
        k[4].Steps=new List<Op>{new Op{Kind="back"},Keys()};
        k[5].Steps=new List<Op>{new Op{Kind="once",Value=l.Pages[1].Id}};
        l.Pages[1].Keys[0].Steps=new List<Op>{new Op{Kind="app",Value=@"C:\Test\optional.exe",Optional=true}};
        var panel=new Simulator();
        using(var engine=new Engine(panel,l)){
            engine.Start();Until(()=>engine.Ready,"macro timeout test");
            panel.beforeSend=()=>Thread.Sleep(590);
            panel.Tap(0);
            Until(()=>engine.Snapshot().Presses==1&&engine.Snapshot().Pending==0,"slow first key");
            Check(panel.events.IsEmpty&&panel.starts.IsEmpty&&engine.Snapshot().Skipped==1,"multi-step key expired before its first commit");
            panel.beforeSend=null;panel.beforeFile=()=>Thread.Sleep(590);
            panel.Tap(1);
            Until(()=>engine.Snapshot().Presses==2&&engine.Snapshot().Pending==0,"slow file preflight");
            Check(panel.events.IsEmpty&&engine.Snapshot().Skipped==2,"macro delayed in validation must not launch");
            panel.beforeFile=null;
            panel.Tap(2);Until(()=>panel.presses==2,"intentional delays before and after the first commit");
            Check(engine.Snapshot().Skipped==2,"planned waits are not unplanned latency");
            panel.beforeSend=()=>Thread.Sleep(590);
            for(int i=3;i<5;i++){
                panel.Tap(i);
                Until(()=>engine.Snapshot().Presses==i+1&&engine.Snapshot().Pending==0,"no-op navigation before keys");
                Check(panel.presses==2&&engine.Snapshot().Skipped==i,"a no-op page step cannot authorize a late shortcut");
            }
            panel.beforeSend=null;
            panel.Tap(5);Until(()=>engine.Ready&&engine.PageName==l.Pages[1].Name,"one-shot page");
            panel.missing=@"C:\Test\optional.exe";panel.beforeFile=()=>Thread.Sleep(590);
            panel.Tap(0);
            Until(()=>engine.Snapshot().Presses==7&&engine.Snapshot().Pending==0,"long optional preflight");
            Check(engine.PageName==l.Pages[1].Name&&engine.Snapshot().Skipped==5,"no stale automatic return after an omitted step");
        }
    }
    static void StalledInput(Layout source){
        var l=source.Copy();l.PublishInputs=false;
        var k=l.Pages[0].Keys;
        k[0].Steps=new List<Op>{new Op{Kind="hold",Value="Radio"}};
        k[1].Steps=new List<Op>{new Op{Kind="hold",Value="Blocked"}};
        foreach(bool registration in new[]{false,true}){
            var panel=new Simulator();
            using(var enter=new ManualResetEventSlim())
            using(var resume=new ManualResetEventSlim())
            using(var engine=new Engine(panel,l)){
                engine.Start();Until(()=>engine.Ready,"release lane test");
                void Block(string name){if(name=="Blocked"){enter.Set();resume.Wait(2500);}}
                if(registration)panel.onRegister=Block;
                else panel.onPress=Block;
                panel.queue.Add(PacketTests.Key(0));
                Until(()=>engine.Snapshot().InputDown==1,"PTT on");
                panel.Tap(1);
                Check(enter.Wait(600),"other callback blocked");
                try{
                    panel.queue.Add(PacketTests.Key(0,false));
                    Until(()=>panel.events.Contains("upRadio"),"PTT up independent of the other callback",750);
                    Check(!panel.events.Contains("upBlocked"),"no concurrent up for the same unfinished down");
                    if(registration)Until(()=>engine.Snapshot().SlowInputs==1,"registration outlasts the button",1200);
                }finally{resume.Set();}
                if(registration){
                    Until(()=>engine.Snapshot().Skipped==1&&engine.Snapshot().SlowInputs==0,"expired registration");
                    Check(!panel.events.Contains("downBlocked")&&!panel.events.Contains("upBlocked"),"expired input never reached SimHub");
                }else{
                    Until(()=>panel.events.Contains("upBlocked"),"release other input once its press returns");
                    Check(panel.events.Count(x=>x=="upBlocked")==1,"one release for the stalled press");
                }
                Check(panel.events.Count(x=>x=="upRadio")==1,"one radio release");
            }
        }
    }
    static void RetryDuringStall(Layout source){
        var l=source.Copy();l.PublishInputs=false;
        var k=l.Pages[0].Keys;
        k[0].Steps=new List<Op>{new Op{Kind="hold",Value="Voice"}};
        k[1].Steps=new List<Op>{new Op{Kind="hold",Value="Stalled"}};
        var panel=new Simulator();
        using(var entered=new ManualResetEventSlim())
        using(var go=new ManualResetEventSlim())
        using(var engine=new Engine(panel,l)){
            panel.onPress=name=>{if(name=="Stalled"){entered.Set();go.Wait(4000);}};
            engine.Start();Until(()=>engine.Ready,"release recovery test");
            panel.queue.Add(PacketTests.Key(0));
            Until(()=>engine.Snapshot().InputDown==1,"held voice input");
            panel.Tap(1);
            Check(entered.Wait(800),"second press entered");
            try{
                panel.releaseFailures=3;
                panel.queue.Add(PacketTests.Key(0,false));
                Until(()=>engine.Snapshot().UnreleasedInputs==1,"report failed assisted up");
                engine.RetryReleases();engine.RetryReleases();
                Until(()=>engine.Snapshot().UnreleasedInputs==0&&panel.events.Contains("upVoice"),"retry while still blocked");
                Check(panel.attempts==4&&panel.events.Count(x=>x=="upVoice")==1&&engine.Snapshot().PendingReleases==1,
                    "three failures, one retry, one blocked input still pending");
            }finally{go.Set();}
            Until(()=>engine.Snapshot().PendingReleases==0&&panel.events.Contains("upStalled"),"recovery completed");
        }
    }
    static void CloseDuringStall(Layout source){
        var l=source.Copy();l.PublishInputs=false;
        for(int i=0;i<5;i++)l.Pages[0].Keys[i].Steps=new List<Op>{new Op{Kind="hold",Value="Radio"+i}};
        var panel=new Simulator();
        using(var entered=new ManualResetEventSlim())
        using(var go=new ManualResetEventSlim())
        using(var engine=new Engine(panel,l)){
            panel.onPress=name=>{if(name=="Radio4"){entered.Set();go.Wait(5000);}};
            engine.Start();Until(()=>engine.Ready,"shutdown during a blocked input");
            for(int i=0;i<5;i++)panel.queue.Add(PacketTests.Key(i));
            Check(entered.Wait(900),"fifth input is blocked");
            try{
                engine.Dispose();
                for(int i=0;i<4;i++)Check(panel.events.Count(x=>x=="upRadio"+i)==1,"shutdown must release Radio"+i);
                Check(!panel.events.Contains("upRadio4"),"never race the unfinished press during shutdown");
            }finally{go.Set();}
            Until(()=>panel.events.Contains("upRadio4")&&engine.Snapshot().PendingReleases==0,"final blocked input returned");
        }
    }
    static void CloseWithStalledRelease(Layout source){
        var l=source.Copy();l.PublishInputs=false;
        l.Pages[0].Keys[0].Steps=new List<Op>{new Op{Kind="hold",Value="Stuck"}};
        l.Pages[0].Keys[1].Steps=new List<Op>{new Op{Kind="hold",Value="Radio"}};
        var panel=new Simulator();
        using(var entered=new ManualResetEventSlim())
        using(var go=new ManualResetEventSlim())
        using(var engine=new Engine(panel,l)){
            panel.onRelease=name=>{if(name=="Stuck"){entered.Set();go.Wait(4000);}};
            engine.Start();Until(()=>engine.Ready,"shutdown with two active inputs");
            panel.queue.Add(PacketTests.Key(0));panel.queue.Add(PacketTests.Key(1));
            Until(()=>engine.Snapshot().InputDown==2,"two completed presses");
            try{
                engine.Dispose();
                Check(entered.IsSet&&panel.events.Contains("upRadio")&&!panel.events.Contains("upStuck"),
                    "the first up cannot block the other up at shutdown");
            }finally{go.Set();}
            Until(()=>panel.events.Contains("upStuck")&&engine.Snapshot().PendingReleases==0,"both releases accounted for");
            Check(panel.attempts==2,"each active hold released once at shutdown");
        }
    }
    static void SameInput(Layout source){
        var l=source.Copy();l.PublishInputs=false;
        l.Pages[0].Keys[0].Steps=new List<Op>{new Op{Kind="hold",Value="Voice"}};
        var panel=new Simulator();
        using(var entered=new ManualResetEventSlim())
        using(var go=new ManualResetEventSlim())
        using(var engine=new Engine(panel,l)){
            panel.onPress=name=>{entered.Set();go.Wait(2400);};
            engine.Start();Until(()=>engine.Ready,"same input test");
            panel.Tap(0);
            Check(entered.Wait(800),"press callback in progress");
            try{
                Until(()=>engine.Snapshot().SlowInputs==1&&engine.Snapshot().PendingReleases==1,"report slow input",1200);
                Check(!panel.events.Contains("upVoice")&&engine.Snapshot().UnreleasedInputs==0,"no parallel up or false retry");
                panel.Tap(2);Until(()=>panel.presses==1,"keys during a blocked input");
            }finally{go.Set();}
            Until(()=>engine.Snapshot().SlowInputs==0&&engine.Snapshot().PendingReleases==0&&panel.events.Contains("upVoice"),
                "clear the diagnostic after a completed release");
            Check(panel.attempts==1,"one release after its own callback");
        }
    }
    static void StudioFiles(Layout source,bool missingHome){
        string root=Directory.CreateDirectory(Path.Combine("build","studio122-"+Guid.NewGuid().ToString("N")+".ulanziProfile")).FullName;
        try{
            string a=Directory.CreateDirectory(Path.Combine(root,"Profiles","A")).FullName;
            string b=Directory.CreateDirectory(Path.Combine(root,"Profiles","B")).FullName;
            string icon=source.Pages[0].Keys[0].Icon;
            Directory.CreateDirectory(Path.Combine(b,"Images"));
            File.WriteAllBytes(Path.Combine(b,"Images","icon.png"),Convert.FromBase64String(icon));
            File.WriteAllText(Path.Combine(root,"manifest.json"),
                @"{""Name"":""Example"",""Pages"":{""Pages"":[""A"",""B""],""Current"":"""+(missingHome?"C":"A")+@"""}}");
            string manifest=@"{""Controllers"":[{""Type"":""Keypad"",""Actions"":{""0_0"":{""ViewParam"":{""IconRel"":""Images/icon.png""}}}}]}";
            File.WriteAllText(Path.Combine(a,"manifest.json"),manifest);
            File.WriteAllText(Path.Combine(b,"manifest.json"),manifest);
            var importer=new Studio(bytes=>Convert.ToBase64String(bytes));
            if(missingHome){
                try{importer.Import(root);}
                catch(InvalidDataException e)when(e.Message.Contains("home page")){return;}
                throw new Exception("explicit missing Studio home must not silently open A");
            }
            var doc=importer.Import(root);
            Check(doc.Pages[0].Keys[0].Missing&&string.IsNullOrEmpty(doc.Pages[0].Keys[0].Icon)&&
                doc.Pages[1].Keys[0].Icon==icon,"do not borrow a same-name icon from another page");
            Check(Commands.Problems(doc,null).Single().Page==doc.Pages[0],"missing icon warning");
            File.WriteAllText(Path.Combine(root,"manifest.json"),@"{""Name"":""Example"",""Pages"":{""Pages"":[""B"",""A""]}}");
            Directory.CreateDirectory(Path.Combine(a,"Art"));
            string alternate=source.Pages[0].Keys[1].Icon;
            File.WriteAllBytes(Path.Combine(a,"Art","icon.png"),Convert.FromBase64String(alternate));
            var available=importer.Import(root);
            Check(available.Home==available.Pages[0].Id&&available.Pages[0].Keys[0].Icon==icon&&
                available.Pages[1].Keys[0].Icon==alternate,"fallback stays on the page and follows the first page when no home is set");
        }finally{Directory.Delete(root,true);}
    }
}
