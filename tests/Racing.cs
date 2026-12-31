using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Vovania.Deck;
using Ab9=Vovania.Deck.Gearbox;
using static Tests;
using static BehaviorTests;

internal static class RacingTests
{
    internal static void Test(Layout source){
        Configuration(source);
        PanelCheck(source);
        AppLinks(source);
        Gearbox(source);
        DirectAb9(source);
        Buttons(source);
        GuardedButton(source);
        Cancellation(source);
        Backpressure(source);
        BlockedAction(source);
        BlockedInput(source);
    }

    static void Configuration(Layout source){
        var l=source.Copy();
        Check(l.Pages[0].WidePage==l.Pages[1].Id&&l.Pages.Skip(1).All(page=>page.WidePage==l.Home),"Vovania wide routes");
        var p=l.Pages[0];
        p.WidePage="";p.OnlyIn="iRacingSim64DX11.exe";
        p.Keys[2].Steps[0].PressMs=125;
        var copy=l.Copy().Pages[0];
        Check(copy.WidePage==""&&copy.OnlyIn==p.OnlyIn&&copy.Keys[2].Steps[0].PulseMs==125,"settings roundtrip");
        var clone=p.Duplicate("clone");
        Check(clone.WidePage==""&&clone.OnlyIn==p.OnlyIn&&clone.Keys[2].Steps[0].PulseMs==125,"settings duplicate");
        p.OnlyIn=@"C:\Games\game.exe";Fails(()=>l.Bytes());p.OnlyIn=null;
        p.WidePage="missing";Fails(()=>l.Bytes());p.WidePage="";
        Check(!Commands.ValidProgramName("game.lnk")&&Commands.ValidProgramName("Game x64.exe"),"foreground restriction");
        var s=new Simulator();
        var key=p.Keys[2];
        key.Steps[0].PressMs=1;Fails(()=>Commands.Run(l,key,s,null,CancellationToken.None));
        key.Steps[0].PressMs=5001;Fails(()=>Commands.Run(l,key,s,null,CancellationToken.None));
        key.Steps[0].PressMs=0;
        key.Steps.Add(new Op{Kind="hold",Value="PTT"});
        Fails(()=>Commands.Run(l,key,s,null,CancellationToken.None));
        Check(s.events.IsEmpty,"invalid hold aborts whole macro");
        l.PublishInputs=true;
        Fails(()=>Commands.Validate(l,new Op{Kind="input",Value="button01"},s));
        Fails(()=>Commands.Validate(l,new Op{Kind="hold",Value="Button13"},s));
        Fails(()=>Shortcuts.Parse("Shift+RShift+D"));
        Check(Commands.Problems(l,s).Any(issue=>issue.Slot==2&&issue.Step==1&&issue.Blocks),"preflight catches invalid hold");
        var launcher=source.Pages[0].Keys[1].Copy();
        launcher.Steps=new List<Op>{
            new Op{Kind="app",Value=@"D:\missing.exe",Optional=true},
            new Op{Kind="app",Value=@"C:\present.exe"}};
        s.missing=launcher.Steps[0].Value;
        Check(Commands.Run(l,launcher,s,null,CancellationToken.None)==1&&s.events.Single()=="open:present.exe","skip optional missing app only");
        launcher.Steps[0].Value="bad.exe";Fails(()=>Commands.Run(l,launcher,s,null,CancellationToken.None));
        Check(s.events.Count==1,"optional flag never bypasses path validation");
        Check(l.Format==3&&source.Format==3,"racing keys cannot be silently downgraded");
        var old=new Layout{Home="test",Pages={new Sheet{Id="test"}}};
        Check(old.Copy().Format==1,"plain layout stays compatible");
        old.Pages[0].OnlyIn="game.exe";
        Check(old.Copy().Format==2,"an app restriction still requires format 2");
        Console.WriteLine("Race settings, migration, wide-display routes, invalid input and shortcut safeguards OK.");
    }
    static void PanelCheck(Layout source){
        var l=source.Copy();l.PublishInputs=true;
        var panel=new Simulator{ack=false};
        using(var controller=new Engine(panel,l)){
            controller.Start();Until(()=>controller.Ready,"test panel ready");
            controller.TestMode(true);
            panel.queue.Add(PacketTests.Key(0));
            panel.queue.Add(PacketTests.Key(0,true,2));
            Until(()=>controller.Snapshot().Duplicates==1,"repeated test press");
            Check(controller.Snapshot().Tested==0&&controller.Snapshot().HeldButtons=="1","require release to pass a test");
            controller.TestMode(false);
            controller.TestMode(true);
            panel.queue.Add(PacketTests.Key(0,false));
            Until(()=>controller.Snapshot().UsbReleases==1,"release across tests");
            Check(controller.Snapshot().Tested==0,"a release alone never passes the check");
            for(int i=0;i<13;i++)panel.Tap(i);
            Until(()=>controller.Snapshot().Tested==8191,"13 USB pairs, wide display optional");
            Check(controller.Snapshot().TestProgress.Contains("13/13")&&controller.Snapshot().TestProgress.Contains("untested"),"separate wide display status");
            panel.Tap(13);Until(()=>controller.Snapshot().Tested==16383,"wide display tested");
            var status=controller.Snapshot();
            Check(status.UsbReleases==15&&status.HeldButtons=="none"&&status.Presses==15&&status.Duplicates==15,"USB counters ignore duplicate edges");
            Check(panel.events.IsEmpty&&status.Navigations==0,"no output during button test");
            controller.ShowPage(l.Home);
            Until(()=>panel.written==2&&controller.Snapshot().Ready,"manual redraw");
            Check(panel.miniModes.Count(x=>x=='2')==2&&panel.miniModes.Last()=='1',"manual redraw clears and restores even the same widget");
            controller.TestMode(false);
            Check(controller.Snapshot().Tested==16383,"retain last check for diagnostics");
            controller.TestMode(true);
            Check(controller.Snapshot().Tested==0,"a new test resets the checklist");
        }
        Console.WriteLine("All 13 USB pairs, optional wide key, duplicate reports, test boundaries and forced widget repaint OK.");
    }

    static void AppLinks(Layout source){
        var l=source.Copy();var s=new Simulator();
        var routes=new AppRouting();
        Check(!routes.Due(l,0),"app checks disabled by default");
        var linked=l.Copy();
        linked.Pages[1].ActivateFor="example.exe";
        linked.Pages[2].ActivateFor="EXAMPLE.EXE";Fails(()=>linked.Bytes());
        linked.Pages[2].ActivateFor=null;
        Check(linked.Pages[1].Duplicate("copy").ActivateFor==null,"no duplicate app link");
        var screen=new Request(linked,linked.Pages[0],null);
        Sheet Observe(long now){
            Check(routes.Due(linked,now),"foreground check scheduled");
            return routes.Observe(s,screen,now);
        }
        Check(Observe(0)==null&&Observe(200)==null&&s.foregroundQueries==0,"ignore transient foreground changes");
        Check(Observe(400)==linked.Pages[1]&&Observe(600)==linked.Pages[1]&&s.foregroundQueries==1,"wait for idle before applying an app link");
        routes.Applied();
        Check(Observe(800)==null,"app link fires once");
        s.foregroundId=2;Check(Observe(1000)==null&&Observe(1400)==null,"no override from another window of same game");
        s.appName="other.exe";s.foregroundId=3;
        Check(Observe(1600)==null&&Observe(2000)==null,"unlinked app leaves page alone");
        s.appName="EXAMPLE.EXE";s.foregroundId=4;
        Check(Observe(2200)==null&&Observe(2600)==linked.Pages[1],"stable re-entry");
        screen=new Request(linked,linked.Pages[2],null);
        s.foregroundId=5;
        Check(Observe(2800)==null&&Observe(3200)==null,"manual page survives a second window of the same game while a link is pending");
        s.appName="other.exe";s.foregroundId=6;
        Check(Observe(3400)==null&&Observe(3800)==null,"stable exit after an abandoned link");
        s.appName="example.exe";s.foregroundId=7;
        Check(Observe(4000)==null&&Observe(4400)==linked.Pages[1],"new game entry can still use the link");
        var panel=new Simulator();
        using(var controller=new Engine(panel,linked)){
            controller.TestMode(true);
            controller.Start();Until(()=>panel.foregroundQueries==1,"app observed during test");
            Check(controller.PageName==linked.Pages[0].Name,"no automatic navigation in test");
            controller.TestMode(false);
            Until(()=>ReadyOn(controller,linked.Pages[1]),"foreground-linked page",3200);
            panel.Tap(10);Until(()=>ReadyOn(controller,linked.Pages[0]),"manual navigation while app stays active");
            Check(panel.foregroundQueries==1,"single foreground query per stable window");
        }
        Console.WriteLine("Opt-in foreground links, transient windows, manual navigation and unlinked applications OK.");
    }
    static void Gearbox(Layout source){
        var l=source.Copy();
        var panel=new Simulator{traffic=true,pressureMs=28};
        var gears=l.Pages[2];gears.OnlyIn="game.exe";gears.Keys[0].Steps.Single().PressMs=110;
        bool injected=false;
        panel.beforeChunk=remaining=>{
            if(injected||panel.written!=1)return;
            injected=true;
            panel.queue.Add(PacketTests.Key(11)); // would mean a different command on Home
            panel.queue.Add(PacketTests.Key(4));
            panel.queue.Add(PacketTests.Key(4,false));
        };
        panel.queue.Add(Wire.Report(Wire.Info,new byte[]{1,2,3,4}));
        using(var controller=new Engine(panel,l)){
            controller.Start();Until(()=>controller.Ready,"home with 0103 traffic",1800);
            Check(panel.signals.Take(5).SequenceEqual(new[]{6,3,16,11,10}),"clock, query, wake, labels, brightness");
            Check(controller.Snapshot().Info==1&&controller.Snapshot().Beats>0,"handshake counters");
            panel.Tap(9);Until(()=>panel.written==2,"gearbox upload");
            var watch=Stopwatch.StartNew();
            Until(()=>ReadyOn(controller,gears),"gearbox accepts input during heartbeats",1200);
            Check(watch.ElapsedMilliseconds<1200&&injected,"no 1.5 second input delay after upload");
            Check(panel.events.IsEmpty&&controller.Snapshot().Skipped>=2,"no command carried through transfer");
            panel.queue.Add(PacketTests.Key(11,true,2));panel.queue.Add(PacketTests.Key(11,false));
            panel.Tap(11);panel.Tap(12);
            foreach(int i in new[]{0,0,1,2,0})panel.Tap(i);
            Until(()=>panel.presses==5,"rapid Shift+F1, F1, F2, F3, F1");
            Check(panel.events.SequenceEqual(new[]{"chord:16+112","chord:16+112","chord:16+113","chord:16+114","chord:16+112"}),"exact tap order and empty slots");
            Check(panel.durations.SequenceEqual(new[]{110,110,20,20,110})&&panel.targets.All(x=>x=="game.exe"),"per-key timing and page foreground");
            for(int i=3;i<10;i++){panel.Tap(i);int target=i+3;Until(()=>panel.presses==target,"gear "+i);}
            Check(panel.starts.Skip(5).SequenceEqual(Enumerable.Range(115,7)),"all ten gearbox modes");
            panel.Tap(4);panel.Tap(10);
            Until(()=>ReadyOn(controller,l.Pages[0]),"return after tap");
            Check(panel.presses==13&&panel.events.Last()=="chord:16+116","back does not eat the previous tap");
            panel.Tap(13);Until(()=>ReadyOn(controller,l.Pages[1]),"wide to stats");
            panel.Tap(13);Until(()=>ReadyOn(controller,l.Pages[0]),"wide to Home");
            Check(panel.miniModes.Count(x=>x=='2')==3&&controller.Snapshot().Navigations==4,"wide routes and clearing");
            Check(panel.foregroundQueries==0,"manual profiles do not poll app names");
            Check(controller.Snapshot().Duplicates>=13&&controller.Snapshot().Pulses==13,"physical duplicates suppressed");
        }
        Console.WriteLine("Gearbox F1–F10, Home, wide display, rapid repeats, stale upload events and heartbeat traffic OK.");
    }

    static void DirectAb9(Layout source){
        var l=source.Copy();var page=l.Pages[2];
        var original=page.Keys.Select(k=>k.Icon).ToArray();
        Check(Ab9.IsDirect(page)==false,"original keyboard gearbox order");
        var originalKey=page.Keys[1].Steps[0];
        originalKey.Value="Shift+F11";Fails(()=>Ab9.Switch(page,true));originalKey.Value="Shift+F2";
        page.Keys[1].Icon=original[3];Fails(()=>Ab9.Switch(page,true));page.Keys[1].Icon=original[1];
        originalKey.PressMs=110;
        Ab9.Switch(page,true);
        Check(Ab9.IsDirect(page)==true&&original.SequenceEqual(page.Keys.Select(k=>k.Icon)),"direct mode preserves personal icons");
        Check(page.Keys.Skip(11).All(k=>k.Empty)&&page.Keys[10].Steps.Single().Value==l.Home,"direct mode keeps Back and blanks");
        var suffixes=new[]{"Sequential","5R1","5R2","6R1","6R2","7R1","7R2","R5","R6","R8"};
        var labels=new[]{"Sequential","5+R Layout 1","5+R Layout 2","6+R Layout 1","6+R Layout 2","7+R Layout 1","7+R Layout 2","R+5 Layout","R+6 Layout","R+8 Layout"};
        const string prefix="MozaPlugin.AZOM.Ab9Layout";
        var panel=new Simulator();
        object online=false;
        string reported=labels[2];
        panel.property=name=>name=="MozaPlugin.AZOM.Ab9Connected"?online:
            name==prefix?reported:throw new InvalidOperationException("Unexpected property");
        panel.onHub=name=>reported=labels[Array.IndexOf(suffixes,name.Substring(prefix.Length))];
        l.Home=page.Id;
        using(var controller=new Engine(panel,l)){
            controller.Start();Until(()=>controller.Ready,"AB9 start");
            panel.Tap(0);Until(()=>controller.Snapshot().Failed==1,"AB9 disconnected");
            online=null;panel.Tap(1);Until(()=>controller.Snapshot().Failed==2,"AZOM absent");
            Check(panel.events.IsEmpty,"no fallback and no action if disconnected");
            online=true;
            Check(controller.ReadGearbox()==labels[2]&&panel.events.IsEmpty,"connection check is read-only");
            for(int i=0;i<10;i++){
                panel.Tap(i);int target=i+1;
                Until(()=>controller.Snapshot().Completed==target,"AZOM mode "+target);
                Check(reported==labels[i]&&panel.events.Last()=="hub:"+prefix+suffixes[i],"icon to AZOM action "+target);
            }
            Check(controller.Snapshot().Ab9Matches==10&&panel.events.Count==10&&panel.presses==0,"one direct action per button");
            panel.onHub=null;panel.Tap(0);
            Until(()=>controller.Snapshot().Failed==3,"unconfirmed AZOM change");
            Check(panel.events.Count==11&&controller.Snapshot().Ab9Requests==11&&controller.Snapshot().Ab9Matches==10&&panel.presses==0,"no retry or automatic keyboard fallback");
            // Hold the preflight open so that Back definitely reaches the
            // engine between accepting the AB9 tap and submitting its action.
            using(var reading=new ManualResetEventSlim())
            using(var ready=new ManualResetEventSlim()){
                var previous=panel.property;
                panel.property=name=>{reading.Set();ready.Wait(1200);return previous(name);};
                panel.onHub=name=>reported=labels[Array.IndexOf(suffixes,name.Substring(prefix.Length))];
                panel.Tap(3);
                Check(reading.Wait(600),"AB9 check started");
                panel.Tap(10);Until(()=>controller.PageName==l.Pages[0].Name,"return during AZOM preflight");
                ready.Set();
                Until(()=>controller.Snapshot().Ab9Matches==11,"Back preserves the requested AB9 mode");
                Check(panel.events.Count==12&&panel.events.Last()=="hub:"+prefix+"6R1"&&panel.presses==0,"one AB9 command, no shortcut fallback");
                Until(()=>controller.Ready,"return from AZOM");
            }
        }
        var saved=l.Copy();
        Check(saved.Format==3&&Ab9.IsDirect(saved.Pages[2])==true,"saved direct mode");
        Ab9.Switch(saved.Pages[2],false);
        Check(Ab9.IsDirect(saved.Pages[2])==false&&saved.Pages[2].Keys[1].Steps.Single().PulseMs==110,"restore keyboard mode and timings");
        Console.WriteLine("All ten AZOM mappings, AB9 status checks, no fallback on failure and reversible edits OK.");
    }

    static void Buttons(Layout source){
        var l=source.Copy();l.PublishInputs=false;
        l.Pages[0].Keys[0].Steps=new List<Op>{new Op{Kind="hold",Value="Radio"}};
        var panel=new Simulator{releaseFailures=1};
        using(var controller=new Engine(panel,l)){
            controller.Start();Until(()=>controller.Ready,"radio ready");
            Check(panel.registration.Single()=="Radio"&&panel.events.IsEmpty,"named hold registered without output");
            panel.queue.Add(PacketTests.Key(0));
            panel.queue.Add(PacketTests.Key(0,true,2));
            Until(()=>panel.events.Contains("downRadio"),"radio press");
            panel.Tap(5);Until(()=>panel.presses==1,"hotkey while talking");
            panel.queue.Add(PacketTests.Key(0,false));
            Until(()=>panel.events.Contains("upRadio"),"radio release retry");
            Check(panel.attempts==2&&panel.events.Count(x=>x=="downRadio")==1,"retry up only");
            panel.queue.Add(PacketTests.Key(0));Until(()=>controller.Snapshot().InputDown==2,"hold for test");
            controller.TestMode(true);Until(()=>controller.Snapshot().InputUp==2,"release on Test");
            panel.queue.Add(PacketTests.Key(0,false));panel.Tap(13);Until(()=>controller.LastKey==14,"wide test");
            Check(controller.PageName==l.Pages[0].Name&&panel.presses==1,"test mode suppresses navigation and actions");
            controller.TestMode(false);
            panel.queue.Add(PacketTests.Key(0));Until(()=>controller.Snapshot().InputDown==3,"hold before page");
            panel.Tap(9);Until(()=>controller.Snapshot().InputUp==3,"release on page");
            panel.queue.Add(PacketTests.Key(0,false));
            Until(()=>ReadyOn(controller,l.Pages[2]),"gearbox after hold");
            controller.Back();Until(()=>ReadyOn(controller,l.Pages[0]),"back from radio");
            panel.queue.Add(PacketTests.Key(0));Until(()=>controller.Snapshot().InputDown==4,"hold on unload");
        }
        Check(panel.events.Count(x=>x=="upRadio")==4,"release on unload");
        Console.WriteLine("Push-to-talk press/release, retry, test, navigation and unload OK.");
    }
    static void GuardedButton(Layout source){
        var l=source.Copy();l.PublishInputs=true;
        var button=l.Pages[0].Keys[2];button.Confirm=true;
        Check(button.Copy().Confirm&&l.Copy().Format==3,"confirmation setting survives copies");
        var panel=new Simulator();
        using(var controller=new Engine(panel,l)){
            controller.Start();Until(()=>controller.Ready,"guarded button ready");
            panel.Tap(2);Until(()=>controller.Snapshot().Skipped==1,"short press ignored");
            Check(panel.events.IsEmpty,"no raw input or shortcut from an accidental tap");
            panel.queue.Add(PacketTests.Key(2));
            Until(()=>controller.Pressed(2),"first deliberate hold");
            Thread.Sleep(850);
            Check(panel.events.IsEmpty,"no output before physical release");
            panel.queue.Add(PacketTests.Key(2,false));
            Until(()=>panel.presses==1&&controller.Snapshot().InputUp==1,"confirmed release");
            Check(panel.events.Count==3&&panel.events.Contains("down2")&&panel.events.Contains("up2"),"one tap and one raw pair");
            panel.queue.Add(PacketTests.Key(2));Until(()=>controller.Pressed(2),"hold at test boundary");
            controller.TestMode(true);controller.TestMode(false);
            panel.queue.Add(PacketTests.Key(2,false));panel.Tap(3);Until(()=>panel.presses==2,"action after leaving test");
            Check(panel.events.Count(x=>x=="down2")==1&&panel.events.Count(x=>x=="chord:17+18+84")==1,"test cancels pending confirmation");
        }
        Console.WriteLine("Guarded release, accidental tap suppression and cancellation on test mode OK.");
    }

    static void Cancellation(Layout source){
        var l=source.Copy();var first=l.Pages[0];
        first.Keys[0].Steps=new List<Op>{new Op{Kind="wait",Value="180"},new Op{Kind="keys",Value="Ctrl+D"}};
        var panel=new Simulator{pressureMs=70};
        using(var controller=new Engine(panel,l)){
            controller.Start();Until(()=>controller.Ready,"queue ready");
            panel.Tap(0);panel.Tap(9);
            Until(()=>ReadyOn(controller,l.Pages[2]),"delayed macro stopped");
            Check(panel.presses==0&&controller.Snapshot().Cancelled==1,"no delayed controls from another page");
            panel.Tap(1);panel.Tap(2);panel.Tap(3);
            Until(()=>controller.Snapshot().Pending==3&&panel.starts.Count==1,"commands queued");
            controller.TestMode(true);Until(()=>controller.Snapshot().Pending==0,"cancel queue");
            Check(panel.presses==0&&controller.Snapshot().Cancelled==4,"test cancels pending and in-flight work");
            controller.TestMode(false);
            int before=panel.starts.Count;
            panel.Tap(0);panel.Tap(1);
            Until(()=>controller.Snapshot().Pending==2&&panel.starts.Count==before+1,"first tap submitted, second still waiting");
            panel.foregroundId=2;Until(()=>controller.Snapshot().Pending==0,"stale window");
            Check(panel.presses==1&&controller.Snapshot().Failed==1&&panel.events.Single()=="chord:16+112","skip only the pending tap after a foreground change");
            panel.failTaps=1;panel.Tap(3);
            Until(()=>controller.Snapshot().Failed==2,"delivery failure");
            panel.Tap(4);Until(()=>panel.presses==2,"subsequent tap");
            Check(panel.events.Last()=="chord:16+116"&&panel.starts.Count(x=>x==115)==1,"no blind command retry");
        }
        Console.WriteLine("Delayed command cancellation, focus change, rejection without replay and recovery OK.");
    }
    static void Backpressure(Layout source){
        var l=source.Copy();l.PublishInputs=true;
        var panel=new Simulator{pressureMs=170};
        using(var entered=new ManualResetEventSlim())
        using(var release=new ManualResetEventSlim())
        using(var controller=new Engine(panel,l)){
            panel.onPress=name=>{if(name=="Button03"){entered.Set();release.Wait(1800);}};
            controller.Start();Until(()=>controller.Ready,"backpressure ready");
            panel.Tap(2);Check(entered.Wait(800),"SimHub callback entered");
            for(int i=0;i<11;i++)panel.Tap(3);
            Until(()=>controller.Snapshot().Presses==12,"USB while host waits",700);
            Check(controller.Snapshot().Skipped>=5,"bounded queue overflow reported");
            release.Set();Until(()=>controller.Snapshot().InputUp==12,"raw release pairs");
            Until(()=>controller.Snapshot().Pending==0,"stale pending taps expire");
            Check(panel.presses>0&&panel.presses<=4&&panel.presses+controller.Snapshot().Skipped==12,"bounded expiry accounting");
            Check(panel.events.Count(x=>x=="down3")==11&&panel.events.Count(x=>x=="up3")==11,"duplicate-free raw pairs");
        }
        Console.WriteLine("Bounded tap queue, expiry and USB reads during delayed SimHub callbacks OK.");
    }
    static void BlockedAction(Layout source){
        var l=source.Copy();var keys=l.Pages[0].Keys;
        keys[0].Steps=new List<Op>{new Op{Kind="hub",Value="OtherPlugin.Wait"}};
        keys[1].Steps=new List<Op>{new Op{Kind="hub",Value="OtherPlugin.NextPage"}};
        keys[2].Steps=new List<Op>{new Op{Kind="input",Value="Fresh"}};
        var panel=new Simulator();
        using(var blocker=new ManualResetEventSlim())
        using(var controller=new Engine(panel,l)){
            panel.onHub=name=>{if(name=="OtherPlugin.Wait")blocker.Wait(2200);};
            controller.Start();Until(()=>controller.Ready,"hub isolation ready");
            panel.Tap(0);Until(()=>panel.events.Contains("hub:OtherPlugin.Wait"),"blocked action");
            for(int i=0;i<6;i++)panel.Tap(1);
            Until(()=>controller.Snapshot().Pending==7,"filled hub queue");
            panel.Tap(5);Until(()=>panel.presses==1,"keys remain independent of slow hub action",600);
            controller.TestMode(true);controller.TestMode(false);
            Check(controller.Snapshot().Pending==1&&controller.Snapshot().Cancelled==6,"cancelled slots immediately reusable");
            panel.Tap(2);Until(()=>controller.Snapshot().Pending==2,"fresh input after test");
            blocker.Set();Until(()=>panel.events.Contains("input:Fresh"),"fresh input delivered");
            blocker.Reset();panel.Tap(0);
            Until(()=>panel.events.Count(x=>x=="hub:OtherPlugin.Wait")==2,"second blocked action");
            panel.Tap(1);panel.Tap(9);Until(()=>controller.PageName==l.Pages[2].Name,"new page");
            blocker.Set();Until(()=>controller.Snapshot().Pending==0,"drain old actions");
            Check(!panel.events.Contains("hub:OtherPlugin.NextPage"),"no delayed hub navigation from previous page");
        }
        Console.WriteLine("Blocked SimHub calls, separate keyboard delivery and complete queue cancellation OK.");
    }
    static void BlockedInput(Layout source){
        var l=source.Copy();l.PublishInputs=true;
        var panel=new Simulator();
        l.Pages[0].Keys[0]=new KeyDef();
        l.Pages[0].Keys[1]=new KeyDef();
        l.Pages[0].Keys[2]=new KeyDef();
        using(var blocker=new ManualResetEventSlim())
        using(var controller=new Engine(panel,l)){
            panel.onPress=name=>{if(name=="Button01")blocker.Wait(2200);};
            controller.Start();Until(()=>controller.Ready,"input timeout ready");
            panel.Tap(0);Until(()=>panel.events.Contains("down0"),"blocked raw press");
            for(int i=0;i<23;i++)panel.Tap(1);
            Until(()=>controller.Snapshot().Presses==24&&panel.queue.Count==0,"queued input contacts");
            controller.TestMode(true);
            var invalid=PacketTests.Key(0);invalid[9]=3;
            panel.queue.Add(invalid);
            Until(()=>controller.Snapshot().InvalidKeys==1,"malformed key report recorded");
            Check(controller.Snapshot().LastFrame=="0101 / 03-00-01-01","only button fields retained");
            controller.TestMode(false);panel.Tap(2);Until(()=>controller.LastKey==3,"fresh raw press");
            blocker.Set();Until(()=>controller.Snapshot().InputUp==2,"in-flight and fresh raw releases");
            Check(panel.events.SequenceEqual(new[]{"down0","up0","down2","up2"}),"raw queue cancellation without lost release");
        }
        Console.WriteLine("Blocked raw input, diagnostic frame filter and release ownership across test mode OK.");
    }
}
