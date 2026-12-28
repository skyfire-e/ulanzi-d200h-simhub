using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Vovania.Deck;
using static Tests;
using static BehaviorTests;

internal static class Regression123
{
    internal static void Test(Layout source){
        Delivery(source);
        Cancellation(source);
        ManualPage(source);
        OneAction(source);
        TestBoundary(source);
        Console.WriteLine("Windows delivery and cancellation counters, manual navigation, automatic return and fresh USB test events OK.");
    }
    static Layout KeyLayout(Layout source){
        var l=source.Copy();l.PublishInputs=false;
        l.Pages[0].Keys[0].Steps=new List<Op>{new Op{Kind="keys",Value="Shift+F1"}};
        return l;
    }
    static void Delivery(Layout source){
        var keys=new KeyboardTests.Probe();
        var panel=new Simulator{foregroundId=10,keyboard=keys};
        using(var engine=new Engine(panel,KeyLayout(source))){
            engine.Start();Until(()=>engine.Ready,"input diagnostics ready");
            PanelStatus Press(int index,params int[] results){
                foreach(int value in results)keys.results.Enqueue(value);
                panel.Tap(0);
                Until(()=>engine.Snapshot().Presses==index&&engine.Snapshot().Pending==0,"completed keyboard dispatch");
                return engine.Snapshot();
            }
            var first=Press(1);
            Check(first.Pulses==1&&first.AcceptedShortcuts==1&&first.Completed==1&&
                engine.Counter(s=>s.AcceptedShortcuts)==first.AcceptedShortcuts,"one complete Windows tap");
            var rejected=Press(2,0);
            Check(rejected.RejectedShortcuts==1&&rejected.AcceptedShortcuts==1&&rejected.Failed==1,"rejected before delivery");
            var partial=Press(3,1);
            Check(partial.PartialShortcuts==1&&partial.FailedKeyReleases==0&&keys.writes.Last()=="up 16","partial key-down, complete recovery");
            var stuck=Press(4,2,1,0,0);
            Check(stuck.FailedKeyReleases==1&&stuck.AcceptedShortcuts==2&&stuck.Pulses==1&&stuck.Failed==3&&
                stuck.InterruptedShortcuts==0&&keys.PendingKeys=="Shift","accepted but key-up unconfirmed");
            Check(keys.writes.Count(x=>x.StartsWith("down "))==4,"delivery failures never retry down");
        }
    }
    static void Cancellation(Layout source){
        var l=KeyLayout(source);
        var keys=new KeyboardTests.Probe();
        var panel=new Simulator{foregroundId=10,keyboard=keys};
        using(var entered=new ManualResetEventSlim())
        using(var release=new ManualResetEventSlim())
        using(var engine=new Engine(panel,l)){
            keys.waiting=()=>{entered.Set();release.Wait(2500);};
            engine.Start();Until(()=>engine.Ready,"cancellation ready");
            panel.Tap(0);
            Check(entered.Wait(800),"keyboard down already accepted");
            try{
                panel.Tap(0);Until(()=>engine.Snapshot().Pending==2,"second key is queued");
                engine.TestMode(true);
            }finally{release.Set();}
            Until(()=>engine.Snapshot().Pending==0,"interrupted key and queued key cancelled");
            var status=engine.Snapshot();
            Check(status.Cancelled==2&&status.CancelledBeforeKeys==1&&status.CancelledAfterKeys==1&&
                status.Pulses==0&&status.AcceptedShortcuts==1&&status.InterruptedShortcuts==1&&status.FailedKeyReleases==0&&
                status.KeyNotice.Contains("Check the game")&&status.Failed==0,"distinguish cancellation before and after acceptance");
            Check(engine.Counter(s=>s.CancelledBeforeKeys)==1&&engine.Counter(s=>s.CancelledAfterKeys)==1&&
                engine.Counter(s=>s.InterruptedShortcuts)==1,"SimHub counters agree with diagnostics");
            Check(keys.writes.SequenceEqual(new[]{"down 16+112","up 112+16"}),"interrupted tap releases exactly the owned keys");
            engine.TestMode(false);
            Check(engine.Snapshot().KeyNotice!="","warning remains after resuming");
            engine.Clear();
            Check(engine.Snapshot().KeyNotice==""&&engine.Snapshot().InterruptedShortcuts==1,"acknowledge without erasing session counts");
        }
        keys=new KeyboardTests.Probe();
        foreach(int n in new[]{2,1,0,0})keys.results.Enqueue(n);
        panel=new Simulator{foregroundId=10,keyboard=keys};
        using(var engine=new Engine(panel,l)){
            keys.waiting=()=>engine.TestMode(true);
            engine.Start();Until(()=>engine.Ready,"combined cancellation and release failure");
            panel.Tap(0);
            Until(()=>engine.Snapshot().Failed==1&&engine.Snapshot().Pending==0,"release attempts exhausted");
            var status=engine.Snapshot();
            Check(status.AcceptedShortcuts==1&&status.InterruptedShortcuts==1&&status.FailedKeyReleases==1&&
                status.CancelledAfterKeys==1&&status.Cancelled==1&&status.KeyNotice!=""&&keys.PendingKeys=="Shift",
                "release error cannot hide the earlier cancellation or an accepted key-down");
        }
        l.Pages[0].Keys[0].Steps.Add(new Op{Kind="wait",Value="1500"});
        l.Pages[0].Keys[0].Steps.Add(new Op{Kind="keys",Value="F2"});
        panel=new Simulator{foregroundId=10,keyboard=new KeyboardTests.Probe()};
        using(var engine=new Engine(panel,l)){
            engine.Start();Until(()=>engine.Ready,"macro cancellation ready");
            panel.Tap(0);Until(()=>engine.Snapshot().Pulses==1,"first macro tap completed");
            engine.TestMode(true);Until(()=>engine.Snapshot().Pending==0,"cancel subsequent steps");
            var status=engine.Snapshot();
            Check(status.CancelledAfterKeys==1&&status.InterruptedShortcuts==0&&status.AcceptedShortcuts==1&&status.Pulses==1,
                "interrupted job does not relabel an already completed tap");
        }
    }
    static void ManualPage(Layout source){
        var l=source.Copy();l.PublishInputs=false;
        l.Pages[0].ActivateFor="example.exe";
        l.Pages[0].Keys[0].Steps=new List<Op>{new Op{Kind="hold",Value="Radio"}};
        var panel=new Simulator();
        using(var engine=new Engine(panel,l)){
            engine.Start();Until(()=>engine.Ready,"linked page ready");
            panel.queue.Add(PacketTests.Key(0));
            Until(()=>engine.Snapshot().InputDown==1&&panel.foregroundQueries==1,"defer Home while holding the radio");
            panel.Tap(9);panel.queue.Add(PacketTests.Key(0,false));
            Until(()=>panel.written>=2&&engine.Snapshot().InputUp==1,"manually select the gearbox and release radio",3500);
            Until(()=>engine.Ready&&engine.PageName==l.Pages[2].Name,"gearbox shown");
            Thread.Sleep(520);
            Check(engine.Ready&&engine.PageName==l.Pages[2].Name&&panel.foregroundQueries==1,
                "pending foreground link must not override a manual page selection");
            panel.appName="elsewhere.exe";panel.foregroundId=2;
            Until(()=>panel.foregroundQueries==2,"exit to an unlinked window");
            panel.appName="example.exe";panel.foregroundId=3;
            Until(()=>engine.Ready&&engine.PageName==l.Pages[0].Name,"actual re-entry restores linked page",3500);
        }
    }
    static void OneAction(Layout source){
        var l=source.Copy();l.PublishInputs=false;
        l.Pages[0].Keys[9].Steps[0].Kind="once";
        var gears=l.Pages[2];
        gears.Keys[0].Steps=new List<Op>{
            new Op{Kind="page",Value=gears.Id},new Op{Kind="wait",Value="110"},new Op{Kind="keys",Value="Shift+F1"}};
        gears.Keys[2].Steps=new List<Op>{
            new Op{Kind="page",Value=l.Pages[1].Id},new Op{Kind="keys",Value="Shift+F3"}};
        var panel=new Simulator();
        using(var engine=new Engine(panel,l)){
            engine.Start();Until(()=>engine.Ready,"one-action ready");
            panel.Tap(9);Until(()=>engine.Ready&&engine.PageName==gears.Name,"one-action panel",3500);
            panel.Tap(0);panel.Tap(1);
            Until(()=>engine.Snapshot().Pending==0&&engine.Snapshot().Presses==3,"one-action macro completed");
            Check(panel.presses==1&&engine.Snapshot().Skipped==1&&engine.PageName==l.Pages[0].Name,
                "no-op navigation still reserves one action and returns home");
            Until(()=>engine.Ready,"one-action return painted",3500);
            panel.Tap(9);Until(()=>engine.Ready&&engine.PageName==gears.Name,"one-action panel again",3500);
            panel.Tap(2);Until(()=>panel.presses==2&&engine.Snapshot().Pending==0,"macro with actual navigation");
            Check(engine.PageName==l.Pages[1].Name,"real destination takes precedence over automatic return");
        }
    }
    static void TestBoundary(Layout source){
        var panel=new Simulator();
        using(var engine=new Engine(panel,source)){
            engine.Start();Until(()=>engine.Ready,"test boundary ready");
            for(int i=0;i<2;i++){
                using(var paused=new ManualResetEventSlim())
                using(var resume=new ManualResetEventSlim()){
                    panel.beforeRead=()=>{panel.beforeRead=null;paused.Set();resume.Wait(2500);};
                    Check(paused.Wait(500),"reader is paused");
                    try{
                        panel.Tap(i);
                        if(i==0)engine.TestMode(true);
                        Thread.Sleep(185);
                    }finally{resume.Set();}
                    Until(()=>engine.Snapshot().InputGaps==i+1&&engine.Snapshot().UsbReleases==i+1&&engine.Snapshot().Ready,
                        "gap drained");
                    Check(engine.Snapshot().Tested==0&&panel.events.IsEmpty,"ignore a buffered pair at test entry or after a gap");
                }
            }
            panel.Tap(1);
            Until(()=>engine.Snapshot().Tested==2,"fresh pair must count");
        }
    }
}
