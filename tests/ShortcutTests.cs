using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Vovania.Deck;
using static BehaviorTests;
using static Tests;

internal static class ShortcutTests
{
    static Op Exit(Layout doc)=>doc.Find("9NGutX_tJGkwURnK").Keys[4].Steps[0];
    static Op Sorry(Layout doc)=>doc.Find("9NGutX_tJGkwURnK").Keys[12].Steps[0];

    static Layout Legacy(Layout source){
        var old=source.Copy();
        old.Format=1;old.RacingKeysMigrated=false;old.FastTapsMigrated=false;
        Exit(old).HoldWhilePressed=false;
        foreach(var op in old.Pages.SelectMany(p=>p.Keys).SelectMany(k=>k.Steps))
            if(op.Kind=="keys")op.PressMs=0;
        return old;
    }

    internal static void Upgrade(Layout source,byte[] old){
        var migrated=Layout.Read(old);
        Check(migrated.Format==3&&migrated.Bytes().SequenceEqual(source.Bytes()),
            "an old layout gains only the requested timing settings");
        string folder=Path.Combine(Path.GetTempPath(),"D200H-upgrade-"+Guid.NewGuid().ToString("N"));
        var paths=new ProfilePaths(folder,null);
        Directory.CreateDirectory(Path.GetDirectoryName(paths.Current));
        try{
            byte[] previous=Legacy(source).Bytes();
            File.WriteAllBytes(paths.Current,old);
            File.WriteAllBytes(paths.Previous,previous);
            var view=paths.ReadForSetup(paths.Initial,out string current,out string target,out string revision);
            Check(view.Bytes().SequenceEqual(migrated.Bytes()),"setup preview matches the plugin");
            bool installed=false;
            paths.Plan(view,current,null,target,revision).Apply(()=>installed=true);
            Check(installed&&Files.Read(paths.Current).SequenceEqual(old)&&Files.Read(paths.Previous).SequenceEqual(previous),
                "update leaves existing and previous files byte-for-byte intact");
            Check(Layout.Open(paths.Current).Bytes().SequenceEqual(source.Bytes()),
                "plugin uses all updated timings without rewriting the profile");
        }finally{Directory.Delete(folder,true);}
        Console.WriteLine("Upgrade: current and backup unchanged. 31 fast taps and one physical exit active.");
    }
    static void Migration(Layout source){
        var prior=Legacy(source);
        prior.RacingKeysMigrated=true;Exit(prior).HoldWhilePressed=true;
        var taps=prior.Pages[1].Keys;
        taps[0].Steps[0].PressMs=70;
        taps[1].Steps[0].PressMs=1500;
        taps[2].Steps[0].HoldWhilePressed=true;
        taps[3].Steps.Add(new Op{Kind="wait",Value="100"});
        taps[4].Steps[0].PressMs=19;
        taps[5].Label="My shortcut";taps[5].Steps[0].Value="Ctrl+D";
        Gearbox.Switch(prior.Pages[2],true);
        var upgraded=prior.Copy();
        taps=upgraded.Pages[1].Keys;
        Check(Exit(upgraded).HoldWhilePressed&&taps[0].Steps[0].PulseMs==20&&
            taps[5].Steps[0].PulseMs==20&&taps[5].Steps[0].Value=="Ctrl+D"&&taps[5].Label=="My shortcut",
            "migrate ordinary taps and preserve their shortcuts and labels");
        Check(taps[1].Steps[0].PulseMs==1500&&taps[2].Steps[0].HoldWhilePressed&&
            taps[3].Steps[0].PulseMs==70&&taps[4].Steps[0].PulseMs==19,
            "leave holds, macros and invalid durations alone");
        Check(Gearbox.IsDirect(upgraded.Pages[2])==true,"leave direct gearbox actions active");
        Gearbox.Switch(upgraded.Pages[2],false);
        Check(upgraded.Pages[2].Keys.Take(10).All(k=>k.Steps.Single().PulseMs==20),"restore fast gearbox shortcuts");
        taps[0].Steps[0].PressMs=40;
        Check(upgraded.Copy().Pages[1].Keys[0].Steps[0].PulseMs==40,"keep a later user override");
        var other=Legacy(source);
        foreach(var page in other.Pages)page.Profile="Other";
        Check(other.Copy().Pages.SelectMany(p=>p.Keys).SelectMany(k=>k.Steps)
            .Where(s=>s.Kind=="keys").All(s=>s.PulseMs==70),"do not convert other profiles");
    }
    static void Settings(Layout source){
        var original=Exit(source);var chat=Sorry(source);
        Check(original.Value=="Alt+Ctrl+U"&&original.HoldWhilePressed&&original.PulseMs==0&&
            chat.Value=="Ctrl+Alt+M"&&chat.PulseMs==20&&!chat.LongPress,"physical exit and fast Sorry");
        Check(source.Pages.SelectMany(p=>p.Keys).SelectMany(k=>k.Steps)
            .Count(s=>s.Kind=="keys"&&s.PulseMs==20)==31,"all ordinary shortcuts use 20 ms");
        Migration(source);
        Check(ReviewText.Describe(source).Contains("Hold while pressed")&&ReviewText.Describe(source).Contains("20 ms"),
            "installation review includes both special actions");
        var prior=Legacy(source);Upgrade(source,prior.Bytes());
        prior.Pages[0].Keys[0].Steps[0].Value=@"D:\Custom\Game.exe";
        prior.Pages[0].Name="My page";prior.Home=prior.Pages[1].Id;
        prior.Pages.Reverse();
        var changed=Layout.Read(prior.Bytes());
        Check(Exit(changed).HoldWhilePressed&&Sorry(changed).PulseMs==20&&changed.Pages[2].Name=="My page"&&
            changed.Pages[2].Keys[0].Steps[0].Value==@"D:\Custom\Game.exe","identify by page ID and preserve other edits");
        Exit(changed).HoldWhilePressed=false;Sorry(changed).PressMs=70;
        Check(Exit(changed.Copy()).PulseMs==70&&Sorry(changed.Copy()).PulseMs==70,"save an intentional return to tap");
        foreach(Action<KeyDef> edit in new Action<KeyDef>[]{
            b=>b.Label="My key",b=>b.Icon=null,b=>b.Confirm=true,b=>b.Steps[0].PressMs=70,
            b=>b.Steps[0].Value="Ctrl+D",b=>b.Steps.Add(new Op{Kind="wait",Value="100"})
        }){
            prior=Legacy(source);
            edit(prior.Pages[0].Keys[4]);edit(prior.Pages[0].Keys[12]);
            var saved=prior.Copy();
            Check(!Exit(saved).HoldWhilePressed&&Sorry(saved).PulseMs==(prior.Pages[0].Keys[12].Steps.Count==1?20:70),
                "leave a customized exit and multi-step actions alone");
        }
        var custom=Legacy(source);Exit(custom).PressMs=120;
        custom=custom.Copy();
        Check(custom.Format==3&&Exit(custom).PulseMs==120&&Sorry(custom).PulseMs==20,"upgrade the unedited button independently");
        var l=source.Copy();var key=l.Pages[0].Keys[4];
        var panel=new Simulator();
        Fails(()=>Commands.Run(l,key,panel,null,CancellationToken.None));
        Check(panel.presses==0,"a physical hold cannot be dispatched without a button");
        key.Confirm=true;Fails(()=>l.Bytes());key.Confirm=false;
        key.Steps.Add(new Op{Kind="wait",Value="50"});
        Fails(()=>l.Bytes());
        Check(Commands.Problems(l,panel).Any(x=>x.Slot==4&&x.Step==0&&x.Blocks),"reject a hold inside a macro");
        key.Steps.RemoveAt(1);
        Exit(l).PressMs=20;Fails(()=>l.Bytes());
        Exit(l).HoldWhilePressed=false;Exit(l).PressMs=5000;
        Check(Exit(l.Copy()).TimedHold&&ReviewText.Describe(l).Contains("Timed hold"),"timed mode round trip");
        foreach(int n in new[]{20,30,40,70,500,750,1500,3000,5000}){
            Exit(l).PressMs=n;Commands.Validate(l,Exit(l),panel);
        }
        foreach(int n in new[]{-1,19,5001}){
            Exit(l).PressMs=n;Fails(()=>Commands.Validate(l,Exit(l),panel));
        }
        var gearbox=source.Copy().Pages[2];
        gearbox.Keys[3].Steps[0].HoldWhilePressed=true;
        Check(!Gearbox.IsDirect(gearbox).HasValue,"AB9 switch cannot reinterpret a held shortcut");
    }
    static void FastTaps(Layout source){
        var all=new KeyboardTests.Probe();
        var test=new Simulator{foregroundId=10,keyboard=all};
        foreach(var key in source.Pages.SelectMany(p=>p.Keys))
            if(key.Steps.Count==1&&key.Steps[0].Kind=="keys"&&!key.Steps[0].LongPress)
                Commands.Run(source,key,test,null,CancellationToken.None);
        Check(all.writes.Count==62&&all.waits.SequenceEqual(Enumerable.Range(0,61).Select(i=>i%2==0?20:10)),
            "31 key-down/up pairs at 20 ms with a 10 ms gap between them");
        var keys=new KeyboardTests.Probe();
        var panel=new Simulator{foregroundId=10,keyboard=keys};
        using(var engine=new Engine(panel,source)){
            engine.Start();Until(()=>engine.Ready,"chat ready");
            panel.Tap(12);panel.Tap(12);panel.Tap(12);
            Until(()=>engine.Snapshot().Pulses==3,"three fast taps");
            var status=engine.Snapshot();
            Check(status.Duplicates==3&&status.Presses==3&&status.Skipped==0,"filter USB echoes, preserve real taps");
            Check(keys.writes.SequenceEqual(Enumerable.Repeat(new[]{"down 17+18+77","up 77+18+17"},3).SelectMany(a=>a)),
                "exactly three Sorry chords");
            Check(keys.waits.SequenceEqual(new[]{20,10,20,10,20})&&keys.tick==80,"fast requested waits and gaps");
            keys.tick+=100;
            panel.Tap(11);panel.Tap(11);
            Until(()=>engine.Snapshot().Pulses==5,"two default taps");
            Check(keys.waits.Skip(5).SequenceEqual(new[]{20,10,20}),"Thank you uses the same fast timing");
        }
    }

    static void Physical(Layout source){
        var keys=new KeyboardTests.Probe();
        var panel=new Simulator{foregroundId=10,keyboard=keys};
        using(var down=new ManualResetEventSlim())
        using(var up=new ManualResetEventSlim())
        using(var engine=new Engine(panel,source)){
            keys.written=release=>{if(release)up.Set();else down.Set();};
            engine.Start();Until(()=>engine.Ready,"exit ready");
            panel.queue.Add(PacketTests.Key(4));
            panel.queue.Add(PacketTests.Key(4,true,2));
            Check(down.Wait(700),"physical down");
            panel.Tap(12);
            Until(()=>engine.Snapshot().Skipped==1,"overlap rejected");
            Check(!up.Wait(1550)&&engine.Pressed(4)&&keys.writes.Single()=="down 18+17+85",
                "exit stays down past both 70 ms and 1.5 s, echo ignored");
            panel.queue.Add(PacketTests.Key(4,false));
            Check(up.Wait(400),"physical up");
            Until(()=>engine.Snapshot().Pending==0,"release complete");
            Check(keys.writes.SequenceEqual(new[]{"down 18+17+85","up 85+17+18"})&&
                engine.Snapshot().Pulses==1&&engine.Snapshot().Cancelled==0,"one complete hold with reversed release");
            down.Reset();up.Reset();
            panel.queue.Add(PacketTests.Key(4));
            Check(down.Wait(500),"next press is independent");
            panel.queue.Add(PacketTests.Key(4,false));
            Check(up.Wait(400),"early lift");
            Until(()=>engine.Snapshot().Pulses==2,"early lift completes");
            panel.Tap(12);
            Until(()=>engine.Snapshot().Pulses==3,"fresh chat after lift");
            Check(keys.writes.Count==6&&keys.writes[4]=="down 17+18+77","no delayed replay of overlapping input");
        }
    }

    static void Interrupted(Layout source,string reason){
        var doc=source.Copy();
        bool timed=reason.StartsWith("timed");
        if(timed){Exit(doc).HoldWhilePressed=false;Exit(doc).PressMs=5000;}
        var keys=new KeyboardTests.Probe();
        var panel=new Simulator{foregroundId=10,keyboard=keys};
        using(var down=new ManualResetEventSlim())
        using(var up=new ManualResetEventSlim())
        using(var stall=new ManualResetEventSlim())
        using(var engine=new Engine(panel,doc)){
            keys.written=release=>{if(release)up.Set();else down.Set();};
            engine.Start();Until(()=>engine.Ready,"ready for "+reason);
            panel.queue.Add(PacketTests.Key(4));
            Check(down.Wait(700),"press before "+reason);
            try{
                switch(reason){
                    case "disconnect":panel.removed=true;break;
                    case "page":case "timed page":engine.Shift(1);break;
                    case "test":engine.TestMode(true);break;
                    case "layout":engine.Load(source);break;
                    case "focus":case "timed focus":keys.active=new IntPtr(20);break;
                    case "invalid":
                        var bad=PacketTests.Key(4,false);bad[5]=3;bad[6]=0;panel.queue.Add(bad);
                        break;
                    case "late down":
                        Thread.Sleep(210);panel.queue.Add(PacketTests.Key(4));break;
                    case "stall":case "timed stall":panel.beforeRead=()=>stall.Wait(1600);break;
                    case "dispose":engine.Dispose();break;
                    default:throw new Exception("unrecognized boundary");
                }
                Check(up.Wait(700),"key up on "+reason);
            }finally{stall.Set();}
            Until(()=>engine.Snapshot().Pending==0,"worker stopped on "+reason);
            var result=engine.Snapshot();
            if(reason.EndsWith("focus"))Check(result.KeyNotice.Contains("active window changed"),"focus diagnostic");
            if(reason.EndsWith("stall"))Check(result.KeyNotice.Contains("USB input"),"stalled reader diagnostic");
            if(reason=="late down")Check(result.KeyNotice.Contains("without a release"),"ambiguous down diagnostic");
            if(reason=="page"||reason=="timed page")Check(result.KeyNotice.Contains("Page changed"),"page diagnostic");
            Check(result.CancelledAfterKeys==1&&result.InterruptedShortcuts==1&&result.FailedKeyReleases==0&&
                keys.writes.SequenceEqual(new[]{"down 18+17+85","up 85+17+18"}),"cancel once, release once on "+reason);
        }
    }
    static void PendingRelease(Layout source){
        var keys=new KeyboardTests.Probe();
        var panel=new Simulator{foregroundId=10,keyboard=keys};
        using(var entered=new ManualResetEventSlim())
        using(var unblock=new ManualResetEventSlim())
        using(var engine=new Engine(panel,source)){
            engine.Start();Until(()=>engine.Ready,"queue ready");
            keys.waiting=()=>{entered.Set();unblock.Wait(1400);};
            panel.Tap(11);Check(entered.Wait(700),"earlier tap started");
            try{
                panel.Tap(4);
                Until(()=>engine.Snapshot().UsbReleases>=2&&engine.Snapshot().Pending==2,"release before exit reaches the keyboard");
            }finally{unblock.Set();}
            Until(()=>engine.Snapshot().Pending==0,"drain released hold");
            Check(keys.writes.Count==2&&engine.Snapshot().CancelledBeforeKeys==1,"no late key-down after the finger is gone");
        }
    }
    static void Timed(Layout source){
        var doc=source.Copy();Exit(doc).HoldWhilePressed=false;Exit(doc).PressMs=750;
        var keys=new KeyboardTests.Probe();
        var panel=new Simulator{foregroundId=10,keyboard=keys};
        using(var down=new ManualResetEventSlim())
        using(var up=new ManualResetEventSlim())
        using(var engine=new Engine(panel,doc)){
            var timer=new Stopwatch();
            keys.written=release=>{if(release){timer.Stop();up.Set();}else{timer.Start();down.Set();}};
            engine.Start();Until(()=>engine.Ready,"timed ready");
            panel.Tap(4);Check(down.Wait(700),"timed down");
            Until(()=>!engine.Pressed(4),"finger released");
            Check(up.Wait(1800)&&timer.ElapsedMilliseconds>=745,"timed hold outlives physical up");
            Until(()=>engine.Snapshot().Pulses==1,"timed hold complete");
            Check(keys.writes.Count==2,"one timed press and one release");
        }
    }

    static void Ownership(){
        var target=new IntPtr(10);
        var keys=new KeyboardTests.Probe();
        var chord=Shortcuts.Parse("Alt+Ctrl+U");
        using(var hold=new KeyboardHold(()=>true,true)){
            keys.physical.Add(162);
            keys.written=up=>{if(!up)keys.physical.Remove(162);};
            var delivery=new KeyDelivery();
            try{
                keys.Send(chord,0,target,null,CancellationToken.None,null,delivery,hold);
                throw new Exception("missing borrowed Ctrl must interrupt the hold");
            }catch(OperationCanceledException){}
            Check(delivery.Interrupted&&delivery.Released&&keys.writes.SequenceEqual(new[]{"down 18+85","up 85+18"}),
                "never release a borrowed Ctrl, never keep Alt+U active without it");
        }
        keys=new KeyboardTests.Probe();
        using(var hold=new KeyboardHold(()=>true,true)){
            keys.results.Enqueue(2);
            Fails(()=>keys.Send(chord,0,target,null,CancellationToken.None,null,new KeyDelivery(),hold));
            Check(keys.writes.SequenceEqual(new[]{"down 18+17+85","up 17+18"}),"partial keydown releases accepted keys only");
        }
        keys=new KeyboardTests.Probe();
        using(var hold=new KeyboardHold(()=>true,true)){
            keys.written=up=>{if(!up)hold.Up.Set();};
            keys.results.Enqueue(3);keys.results.Enqueue(1);keys.results.Enqueue(2);
            keys.Send(chord,0,target,null,CancellationToken.None,null,new KeyDelivery(),hold);
            Check(keys.writes.SequenceEqual(new[]{"down 18+17+85","up 85+17+18","up 17+18"}),"retry only missing key-up events");
        }
    }
    static void MacroCollision(Layout source){
        var doc=source.Copy();
        doc.Pages[0].Keys[0].Steps=new List<Op>{
            new Op{Kind="keys",Value="F1"},new Op{Kind="wait",Value="400"},new Op{Kind="keys",Value="F2"}};
        var keys=new KeyboardTests.Probe();
        var panel=new Simulator{foregroundId=10,keyboard=keys};
        using(var engine=new Engine(panel,doc)){
            engine.Start();Until(()=>engine.Ready,"macro ready");
            panel.Tap(0);Until(()=>engine.Snapshot().Pulses==1,"macro first shortcut");
            panel.queue.Add(PacketTests.Key(4));
            Until(()=>engine.Snapshot().Failed==1,"macro cannot wait across an overlapping hold",1400);
            panel.queue.Add(PacketTests.Key(4,false));
            Until(()=>engine.Snapshot().Pending==0,"macro conflict drained");
            Check(keys.writes.SequenceEqual(new[]{"down 112","up 112","down 18+17+85","up 85+17+18"}),
                "no deferred F2 after the release");
        }
    }

    internal static void HoldLimit(){
        var keys=new KeyboardTests.Probe();
        var delivery=new KeyDelivery();
        using(var hold=new KeyboardHold(()=>true,true)){
            var watch=Stopwatch.StartNew();
            try{
                keys.Send(Shortcuts.Parse("Alt+Ctrl+U"),0,new IntPtr(10),null,CancellationToken.None,null,delivery,hold);
                throw new Exception("missing release must reach the safety timeout");
            }catch(HoldInterrupted e){
                Check(e.Message=="Hold limit reached."&&watch.ElapsedMilliseconds>=KeyTiming.HoldLimit-2&&
                    delivery.Interrupted&&delivery.Released&&keys.writes.SequenceEqual(new[]{"down 18+17+85","up 85+17+18"}),
                    "stop a stuck physical contact and release in reverse order");
            }
            Console.WriteLine("Missing up event: 60 s hold limit and release OK.");
        }
    }
    internal static void Test(Layout source){
        Settings(source);
        Ownership();
        FastTaps(source);
        Physical(source);
        Timed(source);
        PendingRelease(source);
        MacroCollision(source);
        foreach(var reason in new[]{"focus","timed focus","page","timed page","test","layout","disconnect",
            "late down","invalid","stall","timed stall","dispose"})Interrupted(source,reason);
        Console.WriteLine("Shortcuts: 31 fast shortcuts, three 20 ms chat taps, physical and timed holds, early release, modifiers, macro conflicts and 12 interruption paths OK.");
    }
}
