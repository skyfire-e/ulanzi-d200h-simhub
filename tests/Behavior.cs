using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Linq;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using Vovania.Deck;
using static Tests;

internal sealed class Simulator : IBackend,IPanel,IInputRegistry
{
    internal readonly BlockingCollection<byte[]> queue=new BlockingCollection<byte[]>();
    internal readonly ConcurrentQueue<string> events=new ConcurrentQueue<string>();
    internal readonly ConcurrentQueue<char> miniModes=new ConcurrentQueue<char>();
    internal volatile bool conflict=false,ack=true,removed=false;
    internal int written,closes,presses;
    internal readonly ConcurrentQueue<int> durations=new ConcurrentQueue<int>();
    internal readonly ConcurrentQueue<int> starts=new ConcurrentQueue<int>();
    internal readonly ConcurrentQueue<int> signals=new ConcurrentQueue<int>();
    internal readonly ConcurrentQueue<string> registration=new ConcurrentQueue<string>();
    internal readonly ConcurrentQueue<string> targets=new ConcurrentQueue<string>();
    internal int pressureMs=0,releaseFailures=0,attempts=0,failTaps=0;
    internal volatile bool traffic=false;
    internal Action<int> beforeChunk=null;
    internal Action<int> beforeSignal=null;
    internal Action beforeRead=null,beforeSend=null,beforeFile=null;
    internal Action<string> onRegister=null;
    internal Action<string> onPress=null;
    internal Action<string> onRelease=null;
    internal Action<string> onHub=null;
    internal Func<string,object> property=null;
    internal volatile int foregroundId=1;
    internal volatile string appName="example.exe";
    internal int foregroundQueries=0;
    internal string missing="";
    internal KeyboardOutput<Stroke> keyboard=null;
    int remain;
    public void CheckFile(string file){beforeFile?.Invoke();if(file==missing)throw new FileNotFoundException();}
    public void Open(string file,string args,Action beforeStart){beforeStart?.Invoke();events.Enqueue("open:"+Op.FileName(file));}
    public void Link(string uri,Action beforeStart){beforeStart?.Invoke();events.Enqueue("url");}
    public void HubAction(string name){events.Enqueue("hub:"+name);onHub?.Invoke(name);}
    public void HubInput(string name){events.Enqueue("input:"+name);}
    public IntPtr Foreground()=>new IntPtr(foregroundId);
    public string ForegroundApp(IntPtr window){Interlocked.Increment(ref foregroundQueries);return appName;}
    public object HubProperty(string name)=>property?.Invoke(name);
    public void Register(string name){onRegister?.Invoke(name);registration.Enqueue(name);}
    public void Send(List<Stroke> keys,int milliseconds,IntPtr foreground,string onlyIn,CancellationToken cancel,Action beforeDown,KeyDelivery delivery,KeyboardHold hold){
        if(keyboard!=null){
            keyboard.Send(keys,milliseconds,foreground,onlyIn,cancel,beforeDown,delivery,hold);
            return;
        }
        cancel.ThrowIfCancellationRequested();
        beforeSend?.Invoke();
        if(foreground!=Foreground())throw new InvalidOperationException("focus changed");
        beforeDown?.Invoke();
        starts.Enqueue(keys.Last().Vk);
        targets.Enqueue(onlyIn??"");durations.Enqueue(milliseconds);
        delivery.Requested=keys.Count;
        if(failTaps>0){failTaps--;throw new InvalidOperationException("rejected");}
        delivery.Accepted=keys.Count;
        try{if(pressureMs>0&&cancel.WaitHandle.WaitOne(pressureMs))cancel.ThrowIfCancellationRequested();}
        catch(OperationCanceledException){delivery.Interrupted=true;throw;}
        finally{delivery.Released=true;}
        events.Enqueue("chord:"+string.Join("+",keys.Select(s=>s.Vk)));Interlocked.Increment(ref presses);
    }
    public void InputState(string name,bool down){
        if(!down){
            Interlocked.Increment(ref attempts);
            onRelease?.Invoke(name);
            if(releaseFailures>0){releaseFailures--;throw new InvalidOperationException("up");}
        }
        events.Enqueue((down?"down":"up")+(Commands.IsRaw(name)?(int.Parse(name.Substring(6))-1).ToString():name));
        if(down)onPress?.Invoke(name);
    }
    public IPanel Connect(){return this;}
    public void CheckAvailable(){if(conflict)throw new IOException("conflict");}
    public LoadData? Sample(bool enabled)=>enabled?(LoadData?)new LoadData(1,2,3):null;
    public byte[] Reduce(byte[] data,int level){throw new InvalidOperationException("Vovania must fit");}
    public void Write(byte[] data){
        if(remain>0){beforeChunk?.Invoke(remain);remain-=1024;}
        else if(data[3]==0 && data[4]==1)remain=BitConverter.ToInt32(data,5)-1016;
        else{
            beforeSignal?.Invoke(data[3]*256+data[4]);
            signals.Enqueue(data[3]*256+data[4]);
            if(data[3]==0&&data[4]==6)miniModes.Enqueue((char)data[9]);
            return;
        }
        if(remain<=0){
            Interlocked.Increment(ref written);
            if(ack)queue.Add(PacketTests.Key(0,false,11));
        }
    }
    public byte[] Read(int timeout){
        beforeRead?.Invoke();
        if(removed)throw new IOException("device removed");
        if(traffic&&timeout>0){
            if(queue.TryTake(out byte[] report,Math.Min(timeout,2)))return report;
            return PacketTests.Key(0,false,3);
        }
        queue.TryTake(out byte[] b,timeout);return b;
    }
    public void Dispose(){Interlocked.Increment(ref closes);}
    internal void Tap(int n){
        queue.Add(PacketTests.Key(n));
        queue.Add(PacketTests.Key(n,true,2)); // duplicate press reports
        queue.Add(PacketTests.Key(n,false));
    }
}
internal static class BehaviorTests
{
    // Never combine readiness from the old page with the name of a new
    // page. The two public getters can straddle the USB navigation event.
    internal static bool ReadyOn(Engine engine,Sheet page){
        var state=engine.Snapshot();
        return state.Ready&&!state.Test&&state.Screen?.Page.Id==page.Id&&state.Screen.Page.Name==page.Name;
    }
    internal static void Until(Func<bool> ready,string msg,int limit=2400,Func<string> details=null){
        var watch=Stopwatch.StartNew();
        while(!ready()){
            if(watch.ElapsedMilliseconds>=limit)throw new Exception("Timeout: "+msg+(details==null?"":" · "+details()));
            Thread.Sleep(10);
        }
    }
    internal static void Fails(Action run){
        try{run();}catch(Exception){return;}
        throw new Exception("Expected rejection.");
    }
    internal static void Test(Layout source){
        var l=source.Copy();
        var s=new Simulator();
        var fire=l.Pages[0].Keys[1];
        foreach(var op in fire.Steps.Where(op=>op.Kind=="app"&&!op.IsHub)){
            op.Value=@"C:\Test\"+(fire.Steps.IndexOf(op)+1)+".exe";
        }
        Check(fire.Steps.Where(x=>x.Kind=="wait").All(x=>x.Value=="200"),"200 ms");
        s.missing=fire.Steps[6].Value;
        Fails(()=>Commands.Run(l,fire,s,null,CancellationToken.None));
        Check(s.events.IsEmpty,"no partial execution");
        var warm=new Simulator();
        Commands.Run(l,fire,warm,null,CancellationToken.None);
        Check(string.Join(",",warm.events)=="open:1.exe,open:3.exe,open:5.exe,open:7.exe","warm apps");
        Check(Shortcuts.Parse("ctrl + shift + S").Select(x=>x.Vk).SequenceEqual(new ushort[]{17,16,83}),"example");
        Check(Shortcuts.Parse("CTRL + Shift + Ы").Last().Vk==83,"localized key");
        Check(Shortcuts.Parse("Win + F24").Last().Vk==135,"F24");
        Check(Shortcuts.Parse("Ctrl++").Last().Vk==187 && Shortcuts.Parse("Num+").Last().Vk==107,"plus");
        Fails(()=>Shortcuts.Parse("Ctrl++A"));
        Fails(()=>Commands.Resolve(@"\\remote\drive\thing.exe"));
        Fails(()=>Commands.Resolve("cmd.exe"));
        Fails(()=>Commands.Resolve(@"C:\example.cmd"));
        Check(!Commands.UrlOk("javascript:void(0)")&&!Commands.UrlOk("file:///C:/test")&&Commands.UrlOk("steam://run/2025"),"urls");
        Check(!Commands.UrlOk("steam://run/1//parameters")&&!Commands.UrlOk("http://x@a.b"),"url args");
        Check(Commands.WaitMs("0")==0,"zero delay");Fails(()=>Commands.WaitMs("-1"));
        Fails(()=>Commands.WaitMs("99999999999"));
        var a=new Simulator();
        l.PublishInputs=true;
        using(var engine=new Engine(a,l)){
            Check(a.registration.SequenceEqual(Enumerable.Range(0,13).Select(Commands.RawName))&&a.events.IsEmpty,"register raw inputs without triggering them");
            engine.Start();Until(()=>engine.Ready,"handshake");
            Check(a.written==1 && engine.Connected,"connected");
            Check(a.miniModes.SequenceEqual(new[]{'1','2','1'}),"first connection clears and restores the clock");
            engine.TestMode(true);
            a.Tap(9);Until(()=>engine.LastKey==10,"test press");
            Check(engine.PageName==l.Pages[0].Name && a.events.IsEmpty,"test suppresses navigation and inputs");
            engine.TestMode(false);
            a.Tap(9);
            Until(()=>ReadyOn(engine,l.Pages[2]),"go gearbox");
            Check(a.miniModes.Count(mode=>mode=='2')==1,"same mode avoids repainting the wide screen");
            a.Tap(5);Until(()=>a.presses==1,"Shift F6");
            Check(a.events.Contains("chord:16+117"),"right Shift F6");
            Until(()=>a.events.Contains("down5")&&a.events.Contains("up5"),"input pair");
            a.Tap(10);Until(()=>ReadyOn(engine,l.Pages[0]),"back home");
            Check(a.presses==1,"single dispatch");
            bool readyBefore=engine.Ready;
            engine.Shift(1);
            Check(readyBefore&&engine.PageName==l.Pages[1].Name&&!ReadyOn(engine,l.Pages[1]),
                "a page name change cannot reuse readiness from the preceding page");
            Until(()=>ReadyOn(engine,l.Pages[1]),"next page");
            Check(a.miniModes.TakeLast(2).SequenceEqual(new[]{'2','0'}),"switch to stats clears the wide screen");
            engine.Shift(-1);Until(()=>ReadyOn(engine,l.Pages[0]),"previous page");
            Check(a.miniModes.TakeLast(2).SequenceEqual(new[]{'2','1'}),"switch to clock clears the wide screen");
            a.ack=false;engine.Shift(1);Until(()=>a.written>=6,"sent");
            var replies=engine.Snapshot().Received;
            a.queue.Add(PacketTests.Key(0,false,11));
            a.Tap(0);Until(()=>engine.LastKey==1,"read in waiting state");
            Check(engine.Snapshot().Received==replies+1&&a.presses==1&&!engine.Ready,"stale ack cannot arm the next page");
            a.ack=true;Until(()=>engine.Ready,"action readiness after redraw");
            var k=l.Pages[0].Keys[0];
            k.Steps=new List<Op>{new Op{Kind="wait",Value="250"},new Op{Kind="keys",Value="F1"}};
            engine.Load(l);Until(()=>engine.Ready,"change layout");
            var count=engine.Snapshot().Presses;
            a.Tap(0);Until(()=>engine.Snapshot().Presses>count,"started macro");engine.TestMode(true);
            Thread.Sleep(320);Check(a.presses==1,"cancelled routine");
            engine.TestMode(false);
            l.Pages[0].Keys[9].Steps[0].Kind="once";l.PublishInputs=false;
            engine.Load(l);Until(()=>engine.Ready,"once layout");
            a.Tap(9);Until(()=>ReadyOn(engine,l.Pages[2]),"once");
            a.Tap(0);Until(()=>ReadyOn(engine,l.Pages[0]),"automatic return");
            Check(a.presses==2,"once triggered");
            engine.Shift(0);
        }
        Check(a.closes==1,"handle closed");
        var locked=new Simulator{conflict=true};
        using(var engine=new Engine(locked,l)){
            engine.Start();Until(()=>engine.Snapshot().Link=="conflict","conflict");
            Check(locked.written==0,"no transfer in conflict");
        }
        Console.WriteLine("Behavior: panel macro only, paths, chords, simulated HID, ack, input pairs, navigation, cancellation, conflict OK.");
        More(source);
    }
    static void More(Layout source)
    {
        var l=source.Copy();l.PublishInputs=true;
        var first=l.Pages[0];var third=l.Pages[2];
        first.Keys[0].Steps=new List<Op>{new Op{Kind="wait",Value="3500"},new Op{Kind="keys",Value="Ctrl+D"}};
        first.Keys[2].Steps=new List<Op>{new Op{Kind="input",Value="Ignition"},new Op{Kind="hub",Value="D200HPlugin.NextPage"},new Op{Kind="url",Value="https://example.com/"}};
        var panel=new Simulator();
        using(var controller=new Engine(panel,l)){
            controller.Start();Until(()=>controller.Ready,"new panel");
            panel.Tap(2);Until(()=>panel.events.Contains("url"),"commands");
            Check(panel.events.Contains("input:Ignition")&&panel.events.Contains("hub:D200HPlugin.NextPage"),"SimHub actions");
            panel.Tap(0);panel.Tap(9);Until(()=>ReadyOn(controller,third),"navigation during macro");
            panel.queue.Add(PacketTests.Key(0));
            Until(()=>panel.presses==1&&controller.Pressed(0),"same position on different page",details:()=>{
                var s=controller.Snapshot();
                return $"ready={s.Ready} down={s.UsbDown} mask={s.Mask} gaps={s.InputGaps} duplicates={s.Duplicates} "+
                    $"skipped={s.Skipped} errors={s.Failed} presses={panel.presses} pending={s.Pending}";
            });
            Check(panel.events.Contains("chord:16+112"),"Shift F1");
            panel.removed=true;Until(()=>!controller.Connected&&panel.closes>0,"disconnect");
            Until(()=>panel.events.Count(x=>x=="up0")==2,"release on unplug");
            panel.removed=false;
            Until(()=>ReadyOn(controller,third),"reconnect",4500);
            panel.Tap(0);Until(()=>panel.presses==2,"tap after reconnect");
            Check(!panel.events.Contains("chord:17+68"),"cancel script on unplug");
        }
        Console.WriteLine("Hub actions, same slot across pages, disconnect, held input cleanup and reconnect OK.");
        var slow=new Simulator{ack=false};
        using(var controller=new Engine(slow,l)){
            controller.Start();
            Until(()=>controller.Snapshot().Sent==1,"first page sent without ack");
            slow.queue.Add(PacketTests.Key(3));
            Until(()=>controller.LastKey==4,"press during page load");
            Check(!controller.Ready&&slow.events.IsEmpty,"no action while the page settles");
            Until(()=>controller.Ready,"ready without ack");
            Check(slow.written==1&&controller.Snapshot().Received==0,"no retry or false ack");
            var before=controller.Snapshot().Presses;
            slow.queue.Add(PacketTests.Key(3,true,2)); // still held from before readiness
            slow.queue.Add(PacketTests.Key(3,false));
            slow.Tap(2);
            Until(()=>controller.LastKey==3,"input after releasing held button");
            Check(controller.Snapshot().Presses==before+1&&slow.presses==0,"held press was not replayed");
            slow.Tap(3);Until(()=>slow.presses==1,"verified action");
            slow.queue.Add(PacketTests.Key(0,false,11));
            Until(()=>controller.Snapshot().Received==1,"late ack counted");
            controller.Shift(1);
            Check(!controller.Ready,"previous page readiness invalidated");
            Until(()=>controller.Snapshot().Sent==2,"second page sent without ack");
            slow.Tap(4);Until(()=>controller.LastKey==5,"press during page switch");
            Until(()=>controller.Ready,"second page ready without ack");
            Check(slow.presses==1&&slow.written==2,"no replay or retry on page switch");
        }
        Console.WriteLine("No-ack input, held press suppression and page readiness OK.");
    }
}
