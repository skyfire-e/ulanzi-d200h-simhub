using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Vovania.Deck;
using static Tests;
using static BehaviorTests;

internal static class Reliability
{
    internal static void Test(Layout source)
    {
        Names(source);
        Revisions(source);
        Target(source);
        PendingHold(source);
        DelayedRegistration(source);
        FailedRelease(source);
        UncertainRelease(source);
        ReadGap(source);
        FinalWidget(source);
        Widget(source);
        Console.WriteLine("Reader stalls, widget writes, release ownership, hold cancellation, launch focus and page names OK.");
    }
    static void Names(Layout source){
        var l=source.Copy();
        l.Pages[2].Name="Страница 3";
        Check(Layout.Read(l.Bytes()).Copy().Pages[2].Name=="Страница 3","do not translate a user edit twice");
    }
    static void Revisions(Layout source){
        var old=Files.Resource("Vovania.json");
        var file=System.IO.Path.GetTempFileName();
        try{
            System.IO.File.WriteAllBytes(file,old);
            var doc=Layout.LoadChecked(file,l=>System.IO.File.WriteAllBytes(file,source.Bytes()),out string stamp);
            using(var engine=new Engine(new Simulator(),doc,stamp)){
                engine.Shift(1);
                Check(stamp==Files.Hash(old)&&engine.Snapshot().Screen.Revision==stamp&&stamp!=ProfilePaths.Revision(file),
                    "revision follows loaded bytes across page navigation and external changes");
                var latest=ProfilePaths.Revision(file);
                engine.Load(source,source.Home,latest);
                Check(engine.Snapshot().Screen.Revision==latest,"reloading replaces the base revision");
            }
            Layout rejected=null;
            Fails(()=>rejected=Layout.LoadChecked(file,l=>{throw new FormatException("bad picture");},out _));
            Check(rejected==null,"no live profile on validation failure");
        }finally{System.IO.File.Delete(file);}
    }
    static void Target(Layout source){
        var l=source.Copy();
        var key=l.Pages[0].Keys[0];
        key.Steps=new List<Op>{new Op{Kind="app",Value=@"C:\Test\game.exe"},new Op{Kind="keys",Value="Shift+F1"}};
        var host=new Simulator();
        Fails(()=>Commands.Run(l,key,host,null,CancellationToken.None));
        Check(host.events.IsEmpty&&Commands.Problems(l,host).Any(p=>p.Slot==0&&p.Step==1&&p.Blocks),
            "require an explicit target before launch");
        key.Steps[0]=new Op{Kind="url",Value="steam://run/123"};
        Fails(()=>Commands.Run(l,key,host,null,CancellationToken.None));
        Check(host.events.IsEmpty,"no partial launch for a link without a shortcut target");
        Fails(()=>Commands.Run(l,key,host,null,CancellationToken.None,onlyIn:"game.exe"));
        Check(host.events.SequenceEqual(new[]{"url"})&&host.starts.IsEmpty,"unrelated app stays active");
        host.appName="GAME.exe";host.foregroundId=3;
        Commands.Run(l,key,host,null,CancellationToken.None,new IntPtr(1),"game.exe");
        Check(host.presses==1&&host.targets.Single()=="game.exe","new verified foreground window");
    }
    static void PendingHold(Layout source){
        var l=source.Copy();l.PublishInputs=true;
        var keys=l.Pages[0].Keys;
        keys[0].Steps=new List<Op>{new Op{Kind="hold",Value="Radio"}};
        keys[1].Steps=new List<Op>{new Op{Kind="hold",Value="Second"}};
        var panel=new Simulator();
        using(var paused=new ManualResetEventSlim())
        using(var go=new ManualResetEventSlim())
        using(var engine=new Engine(panel,l)){
            panel.onPress=name=>{if(name=="Radio"){paused.Set();go.Wait(1500);}};
            engine.Start();Until(()=>engine.Ready,"hold test");
            panel.queue.Add(PacketTests.Key(0));
            Check(paused.Wait(500),"first press handed off");
            panel.Tap(1);panel.Tap(9);
            Until(()=>engine.PageName==l.Pages[2].Name,"page change while first callback runs");
            go.Set();
            Until(()=>panel.events.Contains("upRadio")&&panel.events.Contains("up9"),"release started press and deliver raw navigation");
            Check(!panel.events.Any(x=>x.EndsWith("Second"))&&panel.events.Contains("down1")&&panel.events.Contains("up1"),
                "cancel the unstarted named hold only");
        }
    }
    static void DelayedRegistration(Layout source){
        var l=source.Copy();l.PublishInputs=false;
        var keys=l.Pages[0].Keys;
        keys[0].Steps=new List<Op>{new Op{Kind="hold",Value="Voice"}};
        keys[1].Steps=new List<Op>{new Op{Kind="input",Value="Call"}};
        foreach(string boundary in new[]{"timeout","test","page"}){
            var panel=new Simulator();
            using(var entered=new CountdownEvent(2))
            using(var proceed=new ManualResetEventSlim())
            using(var engine=new Engine(panel,l)){
                engine.Start();Until(()=>engine.Ready,"registration test");
                panel.onRegister=name=>{entered.Signal();proceed.Wait(2500);};
                panel.Tap(0);panel.Tap(1);
                Check(entered.Wait(800),"both input kinds are still registering");
                if(boundary=="test")engine.TestMode(true);
                if(boundary=="page"){panel.Tap(9);Until(()=>engine.PageName==l.Pages[2].Name,"navigate before registration");}
                if(boundary=="timeout")Thread.Sleep(580);
                proceed.Set();
                Until(()=>panel.registration.Count>=4&&engine.Snapshot().Pending==0,"registration finished");
                if(boundary=="timeout")Until(()=>engine.Snapshot().Skipped>=2,"both events expired while registering");
                if(boundary=="test")engine.TestMode(false);
                panel.onRegister=null;
                if(boundary=="page")Until(()=>engine.Ready,"new page ready");
                else {panel.Tap(0);Until(()=>panel.events.Contains("upVoice"),"fresh radio after registration");}
                Check(panel.events.Count(x=>x=="downVoice")== (boundary=="page"?0:1)&&!panel.events.Contains("input:Call"),
                    "no stale actions after delayed registration: "+boundary);
            }
        }
    }
    static void FailedRelease(Layout source){
        var l=source.Copy();
        l.Pages[0].Keys[0].Steps=new List<Op>{new Op{Kind="hold",Value="Radio"}};
        l.Pages[0].Keys[1].Steps=new List<Op>{new Op{Kind="input",Value="radio"}};
        var panel=new Simulator{releaseFailures=3};
        using(var engine=new Engine(panel,l)){
            engine.Start();Until(()=>engine.Ready,"release test");
            panel.Tap(0);Until(()=>engine.Snapshot().Failed!=0,"three release failures");
            panel.Tap(0);panel.Tap(1);panel.Tap(2);
            Until(()=>panel.presses==1&&engine.Snapshot().Pending==0,"keyboard still available");
            Check(panel.events.Count(x=>x=="downRadio")==1&&!panel.events.Contains("input:radio"),
                "a failed release cannot generate a second press");
            Check(engine.Snapshot().UnreleasedInputs==1,"failed up survives release of physical button");
            engine.TestMode(true);engine.RetryReleases();engine.RetryReleases();
            Until(()=>engine.Snapshot().UnreleasedInputs==0,"explicit release recovery");
            Check(panel.attempts==4&&panel.events.Count(x=>x=="upRadio")==1,"retry the missing up only");
            engine.TestMode(false);
            panel.Tap(0);Until(()=>panel.events.Count(x=>x=="upRadio")==2,"fresh press after release recovery");
        }
    }
    static void UncertainRelease(Layout source){
        var l=source.Copy();l.Pages[0].Keys[2].Confirm=true;l.PublishInputs=true;
        var panel=new Simulator();
        using(var engine=new Engine(panel,l)){
            engine.Start();Until(()=>engine.Ready,"invalid release test");
            foreach(bool broken in new[]{true,false}){
                panel.queue.Add(PacketTests.Key(2));Until(()=>engine.Pressed(2),"press without a valid matching release");
                if(broken){
                    var bad=PacketTests.Key(2,false);
                    bad[5]=3;bad[6]=0;
                    panel.queue.Add(bad);
                    Until(()=>engine.Snapshot().InvalidKeys==1,"identify a malformed up");
                }
                Thread.Sleep(850);
                panel.Tap(2);
                Until(()=>engine.Snapshot().UsbDown==0&&engine.Snapshot().Pending==0,"consume a second short tap");
                Check(panel.events.IsEmpty&&engine.Snapshot().Skipped==(broken?1:2),
                    "a malformed or missing up must not combine two taps into a hold");
            }
            panel.queue.Add(PacketTests.Key(2));panel.queue.Add(PacketTests.Key(2,true,2));
            Until(()=>engine.Pressed(2),"new clean hold with duplicate down");
            Thread.Sleep(880);panel.queue.Add(PacketTests.Key(2,false));
            Until(()=>panel.presses==1&&panel.events.Contains("up2"),"one command and input after a clean hold");
        }
    }
    static void ReadGap(Layout source){
        var l=source.Copy();l.Pages[0].Keys[2].Confirm=true;l.PublishInputs=true;
        var panel=new Simulator();
        using(var paused=new ManualResetEventSlim())
        using(var go=new ManualResetEventSlim())
        using(var engine=new Engine(panel,l)){
            engine.Start();Until(()=>engine.Ready,"read stall");
            panel.queue.Add(PacketTests.Key(2));Until(()=>engine.Pressed(2),"guard before read stall");
            panel.beforeRead=()=>{paused.Set();go.Wait(2000);};
            Check(paused.Wait(500),"read blocked");
            panel.queue.Add(PacketTests.Key(2,false));panel.Tap(3);panel.Tap(9);
            Thread.Sleep(880);panel.foregroundId=22;go.Set();
            Until(()=>engine.Snapshot().UsbReleases>=3,"stale reports consumed");
            Until(()=>engine.Ready,"re-arm after gap");
            Check(engine.Snapshot().InputGaps==1,"one observed read gap");
            Check(panel.events.IsEmpty&&engine.PageName==l.Pages[0].Name,
                "discard a short hold, stale tap and navigation buffered during reader pause");
            panel.Tap(4);Until(()=>panel.presses==1&&panel.events.Contains("up4"),"fresh input after gap");
        }
    }
    static void FinalWidget(Layout source){
        var l=source.Copy();l.PublishInputs=true;
        var panel=new Simulator();
        using(var paused=new ManualResetEventSlim())
        using(var go=new ManualResetEventSlim())
        using(var engine=new Engine(panel,l)){
            panel.beforeSignal=cmd=>{if(cmd==6&&panel.written==1){paused.Set();go.Wait(1600);}};
            engine.Start();Check(paused.Wait(1800),"widget restore before arming");
            panel.Tap(2);panel.queue.Add(PacketTests.Key(3));panel.Tap(9);
            Until(()=>engine.Snapshot().Presses==3,"consume reports before arming");
            Check(!engine.Ready&&panel.events.IsEmpty&&engine.PageName==l.Pages[0].Name,"no actions before initial widget restore");
            go.Set();Until(()=>engine.Ready,"arm after final widget write");
            panel.queue.Add(PacketTests.Key(3,true,2));panel.queue.Add(PacketTests.Key(3,false));
            Until(()=>engine.Snapshot().UsbDown==0,"held-across-ready released");
            Check(panel.events.IsEmpty,"no buffered command after arming");
            panel.Tap(3);Until(()=>panel.presses==1&&panel.events.Contains("up3"),"first fresh tap");
        }
    }
    static void Widget(Layout source){
        var l=source.Copy();l.Pages[0].Mini="stats";l.Pages[0].Keys[2].Confirm=true;l.PublishInputs=true;
        var panel=new Simulator{traffic=true};
        using(var paused=new ManualResetEventSlim())
        using(var go=new ManualResetEventSlim())
        using(var engine=new Engine(panel,l)){
            engine.Start();Until(()=>engine.Ready,"widget test");
            panel.beforeSignal=cmd=>{if(cmd==6){paused.Set();go.Wait(2000);}};
            Thread.Sleep(600);
            panel.queue.Add(PacketTests.Key(2));
            Until(()=>engine.Pressed(2),"guard before clock write");
            Check(paused.Wait(650),"next periodic widget write");
            panel.queue.Add(PacketTests.Key(2,false));panel.Tap(3);
            Until(()=>panel.presses==1&&engine.Snapshot().UsbReleases==2,"tap while clock write is blocked",450);
            panel.foregroundId=2;
            Thread.Sleep(850);go.Set();
            Until(()=>panel.events.Contains("up3"),"tap release");
            Check(panel.starts.Count==1&&!panel.events.Contains("down2")&&engine.Snapshot().Skipped==1,
                "no false confirmation, raw press or late replay into a new window");
        }
    }
}
