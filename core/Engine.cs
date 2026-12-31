using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Linq;

namespace Vovania.Deck
{
    internal interface IPanel : IDisposable
    {
        void Write(byte[] data);
        byte[] Read(int timeout);
    }
    internal interface IKeyboardStatus
    {
        string PendingKeys {get;}
    }
    internal interface IInputRegistry
    {
        void Register(string name);
    }
    internal interface IBackend : IActions
    {
        void CheckAvailable();
        IPanel Connect();
        LoadData? Sample(bool enabled);
        byte[] Reduce(byte[] data,int level);
        void InputState(string name,bool down);
        string ForegroundApp(IntPtr window);
        object HubProperty(string name);
    }
    internal sealed class PanelStatus
    {
        internal string Link="Looking for D200H over USB…",Fault="",Last="",Result="";
        internal int Sent,Received,Presses,LastKey,Bytes,Mask,Reports,Info,Beats,Invalid,Duplicates,InvalidKeys;
        internal int Skipped,Failed,Completed,Cancelled,Pending,Pulses,InputDown,InputUp,Navigations,Omitted;
        internal int AcceptedShortcuts,InterruptedShortcuts,PartialShortcuts,RejectedShortcuts,FailedKeyReleases;
        internal int CancelledBeforeKeys,CancelledAfterKeys;
        internal int Ab9Requests,Ab9Matches;
        internal int UsbDown,UsbReleases,Tested,InputGaps,UnreleasedInputs;
        internal string PendingKeys="",KeyNotice="";
        internal int SlowInputs,PendingReleases;
        internal string HeldButtons=>UsbDown==0?"none":string.Join(", ",Enumerable.Range(0,Wire.WideSlot+1)
            .Where(i=>(UsbDown&(1<<i))!=0).Select(i=>i==Wire.WideSlot?"wide":(i+1).ToString()));
        internal string TestProgress=>Test&&!TestReady?"Waiting for fresh USB events…":"Checked "+Enumerable.Range(0,Wire.WideSlot).Count(i=>(Tested&(1<<i))!=0)+
            "/13   ·   Wide display "+((Tested&(1<<Wire.WideSlot))!=0?"checked":"untested");
        internal bool Connected,Ready,Test,TestReady;
        internal DateTime LastReport,LastPress;
        internal string LastFrame="",LastPressPage="";
        internal Request Screen;
        internal PanelStatus Copy()=>(PanelStatus)MemberwiseClone();
    }
    internal sealed class Request
    {
        internal readonly Layout Document;
        internal readonly Sheet Page;
        internal readonly string Revision;
        internal Request(Layout doc,Sheet page,string revision){Document=doc;Page=page;Revision=revision;}
    }

    // The connection worker owns the handle and all writes. A single reader
    // uses the independent overlapped read until joined at disconnect.
    internal sealed partial class Engine : IDisposable
    {
        // Leave time between full ZIP writes, independently of the shorter
        // input guard after each write. An ACK has no page or transaction ID.
        const int BundleIntervalMs=1500,InputGuardMs=180;
        readonly object sync=new object();
        readonly PanelStatus state=new PanelStatus();
        readonly IBackend host;
        readonly Thread worker,commands;
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        readonly List<string> history=new List<string>();
        sealed class GuardedPress
        {
            internal long Earliest,Latest;
            internal IntPtr? Focus;
        }
        readonly GuardedPress[] guarded=new GuardedPress[13];
        bool once,started,closed;
        readonly Stopwatch elapsed=Stopwatch.StartNew();
        Request painted;
        long armAfter;
        int testDown;
        long testGeneration;
        string loadedRevision;
        internal Engine(IBackend backend,Layout profile,string revision=null)
        {
            host=backend;
            worker=new Thread(Loop){Name="D200H · USB",IsBackground=true};
            commands=new Thread(()=>CommandLoop(taps)){Name="D200H · Shortcuts",IsBackground=true};
            if(profile!=null)Load(profile,null,revision);
            else state.Link="Load a profile in D200H settings.";
        }
        internal void Start(){
            lock(sync){
                if(closed||started)return;
                commands.Start();worker.Start();started=true;
            }
        }
        // SimHub may poll each counter every frame. Read a single stored
        // value without cloning the panel state or walking the input queues.
        internal int Counter(Func<PanelStatus,int> value){
            lock(sync)return value(state);
        }
        internal PanelStatus Snapshot(){
            PanelStatus copy;
            lock(sync){copy=state.Copy();InputStatus(copy);}
            if(host is IKeyboardStatus keyboard)copy.PendingKeys=keyboard.PendingKeys;
            return copy;
        }
        internal string PageName {get{lock(sync)return state.Screen?.Page.Name??"";}}
        internal bool Connected {get{lock(sync)return state.Connected;}}
        internal string ReadGearbox()=>Gearbox.Read(host);
        internal bool Ready {get{lock(sync)return state.Ready&&!state.Test;}}
        internal int LastKey {get{lock(sync)return state.LastKey;}}
        internal bool Pressed(int i){lock(sync)return state.Ready&&!state.Test&&(state.Mask&(1<<i))!=0;}
        internal void Error(string error){lock(sync)if(!closed)state.Fault=Files.Clip(error,480);}
        internal void Clear(){
            lock(sync){
                if(state.Result==state.KeyNotice)state.Result="";
                state.Fault="";state.KeyNotice="";
            }
        }
        void Failed(int slot,string error){
            lock(sync){
                if(closed)return;
                state.Failed++;
                state.Result=Caption(slot)+" · failed";
                state.Fault=Files.Clip(Caption(slot)+" · "+error,480);
            }
        }
        static string Caption(int slot)=>slot==Wire.WideSlot?"Wide display":"Button "+(slot+1);
        internal void Load(Layout layout,string pageId=null,string revision=null){
            var doc=layout.Copy();
            lock(sync){
                if(closed)return;
                CancelWork(reason:"Layout changed.");ResetInputs();history.Clear();once=false;
                loadedRevision=revision;
                state.Last="";state.Fault="";state.Result="";
                Screen(doc,doc.Find(pageId)??doc.Find(doc.Home));
            }
            // Make the usual bindings discoverable before their first press.
            // Limit eager registrations on a large import. Others are lazy.
            if(host is IInputRegistry registry){
                try{
                    if(doc.PublishInputs)for(int i=0;i<13;i++)registry.Register(Commands.RawName(i));
                    var names=doc.Pages.SelectMany(p=>p.Keys).SelectMany(k=>k.Steps)
                        .Where(op=>op.Kind=="input"||op.Kind=="hold").Select(op=>op.Value)
                        .Where(Commands.ValidInput).Distinct(StringComparer.OrdinalIgnoreCase).Take(128);
                    foreach(var name in names)registry.Register(name);
                }catch(Exception e){Error("Could not register a SimHub input. "+e.Message);}
            }
        }
        void Screen(Layout doc,Sheet page){
            ResetInputs(false);
            state.Screen=new Request(doc,page,loadedRevision);state.Mask=0;
            state.Ready=false;painted=null;
            if(state.Connected)state.Link="Updating the display…";
        }
        internal void TestMode(bool active){
            lock(sync){
                if(closed||state.Test==active)return;
                long generation=Interlocked.Increment(ref testGeneration);
                CancelWork(reason:"Test mode changed.");ResetInputs();state.Test=active;state.Mask=0;
                testDown=0;state.TestReady=false;
                if(active)state.Tested=0;
                state.Last=active?"Testing buttons without running actions":"";
                state.Result="";
                if(active&&state.Connected){
                    // Bound the UI wait. A stalled USB read must leave the
                    // checklist paused until a fresh empty read is observed.
                    var deadline=Stopwatch.StartNew();
                    while(!state.TestReady&&state.Connected&&generation==testGeneration&&!closed&&deadline.ElapsedMilliseconds<120)
                        Monitor.Wait(sync,20);
                }else if(!active&&painted!=null&&painted==state.Screen){
                    // Finish consuming test reports under inhibition before
                    // returning control to a caller that can press a key.
                    state.Ready=false;armAfter=elapsed.ElapsedMilliseconds+20;
                    state.Link="Finishing the button test…";
                    var deadline=Stopwatch.StartNew();
                    while(!state.Ready&&painted!=null&&generation==testGeneration&&!closed&&deadline.ElapsedMilliseconds<120)
                        Monitor.Wait(sync,20);
                }
            }
        }
        internal void ShowPage(string id){
            lock(sync){
                var doc=state.Screen?.Document;var page=doc?.Find(id);
                if(page==null||closed)return;
                CancelWork(reason:"Page reloaded.");ResetInputs();history.Clear();once=false;Screen(doc,page);
            }
        }
        internal void Shift(int direction){
            lock(sync){
                if(closed||state.Test||state.Screen==null)return;
                var screen=state.Screen;var doc=screen.Document;
                int index=doc.Pages.IndexOf(screen.Page);
                var target=direction==0?doc.Find(doc.Home):doc.Pages[(index+doc.Pages.Count+Math.Sign(direction))%doc.Pages.Count];
                Move(screen,new Op{Kind="page",Value=target.Id});
            }
        }
        internal void Back(){
            lock(sync)if(state.Screen!=null)Move(state.Screen,new Op{Kind="back"});
        }
        void Move(Request expected,Op op,Work caller=null){
            if(closed||state.Test||expected!=state.Screen)return;
            var doc=expected.Document;
            Sheet target;
            if(op.Kind=="back"){
                target=history.Count==0?doc.Find(doc.Home):doc.Find(history[history.Count-1]);
                if(history.Count>0)history.RemoveAt(history.Count-1);
                once=false;
            }else{
                target=doc.Find(op.Value);
                if(target==null || target==expected.Page)return;
                if(history.Count>=64)history.RemoveAt(0);
                history.Add(expected.Page.Id);
                once=op.Kind=="once";
            }
            if(target==null||target==expected.Page)return;
            CancelWork(true,caller);
            state.Navigations++;
            Screen(doc,target);
        }
        void Key(Request displayed,int slot,bool down,long earliest,long latest){
            lock(sync){
                if(closed)return;
                int mask=1<<slot;
                if(!down){
                    state.Mask&=~mask;
                    if(slot<guarded.Length&&guarded[slot]!=null){
                        var pending=guarded[slot];guarded[slot]=null;
                        if(state.Ready&&!state.Test&&displayed!=null&&displayed==state.Screen){
                            // A report has no timestamp. Only confirm when the
                            // shortest possible hold is long enough.
                            bool shortHold=earliest-pending.Latest<800;
                            if(shortHold||latest-pending.Earliest>10000){
                                state.Last="";Skip(slot,shortHold?"released too soon":"hold expired");
                            }else Accept(displayed,slot,displayed.Page.Keys[slot],pending.Focus,earliest);
                        }
                    }
                    EndShortcut(slot);ReleaseInputs(slot);return;
                }
                state.Presses++;state.LastKey=slot+1;state.LastPress=DateTime.UtcNow;
                state.LastPressPage=displayed?.Page.Id??"";
                state.Result="";
                string prefix=Caption(slot)+" · ";
                if(state.Test){state.Last=prefix+"detected";return;}
                if(!state.Ready||displayed==null||displayed!=state.Screen){
                    state.Skipped++;state.Last=prefix+"ignored while input was not ready";return;
                }
                state.Mask|=mask;
                if(slot==Wire.WideSlot){
                    var target=displayed.Document.Find(displayed.Page.WidePage);
                    state.Last=prefix+(target==null?"unassigned":"→ "+target.Name);
                    if(target!=null)Move(displayed,new Op{Kind="page",Value=target.Id});
                    return;
                }
                var key=displayed.Page.Keys[slot];
                if(key.Confirm){
                    var pending=new GuardedPress{Earliest=earliest,Latest=latest};
                    if(key.Steps.Any(step=>step.Kind=="keys")){
                        try{pending.Focus=host.Foreground();}
                        catch(Exception e){Failed(slot,e.Message);return;}
                    }
                    guarded[slot]=pending;
                    state.Last=prefix+"hold for 0.8 s, then release";return;
                }
                Accept(displayed,slot,key,null,earliest);
            }
        }
        void Accept(Request displayed,int slot,KeyDef key,IntPtr? focus,long earliest){
            state.Last=Caption(slot)+" · "+(key.Steps.Count==0?"unassigned":Files.Clip(key.Steps[0].Title(displayed.Document),100));
            if(displayed.Document.PublishInputs)PressInput(slot,Commands.RawName(slot),earliest,raw:true);
            Dispatch(displayed,slot,key,focus,earliest);
        }
        void Loop(){
            var token=stop.Token;
            try{
                while(!token.IsCancellationRequested){
                    if(Snapshot().Screen==null){token.WaitHandle.WaitOne(300);continue;}
                    string message="Connect the D200H over USB.";
                    try{
                        host.CheckAvailable();
                        using(var device=host.Connect()){
                            lock(sync){
                                if(closed)return;
                                state.Connected=true;state.Ready=state.TestReady=false;
                                testDown=state.UsbDown=state.Tested=0;
                                state.Link="D200H connected. Preparing the display…";
                            }
                            Serve(device,token);
                        }
                    }catch(OperationCanceledException)when(token.IsCancellationRequested){break;}
                    catch(Exception ex){message=ex.Message;}
                    finally{
                        lock(sync){
                            CancelWork(reason:"Panel disconnected.");ResetInputs();state.Connected=false;
                            testDown=state.UsbDown=state.Mask=0;state.Ready=state.TestReady=false;painted=null;Monitor.PulseAll(sync);
                            state.Link=closed?"Plugin stopped":Files.Clip(message,440);
                        }
                        try{host.Sample(false);}catch(Exception){}
                    }
                    token.WaitHandle.WaitOne(2200);
                }
            }catch(Exception e){Error(e.Message);}
        }
        void CancelGuard(int slot,string reason){
            if(slot>=guarded.Length||guarded[slot]==null)return;
            guarded[slot]=null;state.Mask&=~(1<<slot);state.Last="";
            Skip(slot,reason);
        }
        void Receive(byte[] report,Request displayed,bool[] down,long earliest=0,long latest=0){
            if(report==null)return;
            int command=Wire.Command(report);
            var e=Wire.Parse(report);
            lock(sync){
                if(closed)return;
                state.Reports++;state.LastReport=DateTime.UtcNow;
                if(command==Wire.Info){state.Info++;return;} // Never capture the identity payload.
                if(command==Wire.Heartbeat){state.Beats++;return;}
                if(e!=null&&e.Ack){state.Received++;return;}
                if(command==Wire.Button||command==Wire.Alternate){
                    int p=report[0]==0?1:0;
                    // Retain only the four numeric button fields, never a raw report.
                    state.LastFrame=command.ToString("X4")+(report.Length<p+12?" short":
                        " / "+BitConverter.ToString(report,p+8,4));
                    if(e==null){
                        state.InvalidKeys++;
                        // We cannot identify which key might have been released.
                        // Fail closed but keep USB deduplication until a valid up.
                        for(int i=0;i<guarded.Length;i++)CancelGuard(i,"invalid USB report. Hold cancelled");
                        testDown=state.Mask=0;AbortHolds("Invalid button report.");ResetInputs();
                        if(state.Test)state.Last="Unrecognized key report. Copy the diagnostics summary.";
                    }
                }
                if(e==null){state.Invalid++;return;}
                if(down[e.Slot]==e.Down){
                    state.Duplicates++;
                    if(e.Down)RepeatedDown(e.Slot,latest);
                    // An immediate echo is common. A much later down could
                    // instead be a second tap with the first up missing.
                    if(e.Down&&e.Slot<guarded.Length&&guarded[e.Slot]!=null){
                        var hold=guarded[e.Slot];
                        if(latest-hold.Latest>MaxReadGapMs)CancelGuard(e.Slot,"ambiguous repeated press. Hold cancelled");
                        // Even a fast echo can be the start of a second press
                        // if its predecessor lost the up. Keep the original
                        // upper bound but measure the minimum from this down.
                        else hold.Latest=latest;
                    }
                    return;
                }
                // USB edges are independent of action state. Count a tested
                // button only on a complete pair within one test session.
                int bit=1<<e.Slot;
                if(e.Down){
                    state.UsbDown|=bit;
                    if(state.Test&&state.TestReady)testDown|=bit;
                }else{
                    state.UsbReleases++;
                    state.UsbDown&=~bit;
                    if(state.Test&&state.TestReady)state.Tested|=testDown&bit;
                    testDown&=~bit;
                }
                down[e.Slot]=e.Down;
                if(state.Test&&!state.TestReady)return;
                Key(displayed,e.Slot,e.Down,earliest,latest);
            }
        }
        void Handshake(IPanel panel,CancellationToken token,bool[] down){
            token.ThrowIfCancellationRequested();
            panel.Write(Wire.Clock(DateTime.Now));
            panel.Write(Wire.QueryInfo());
            var watch=Stopwatch.StartNew();
            while(watch.ElapsedMilliseconds<300){
                token.ThrowIfCancellationRequested();
                Receive(panel.Read(20),null,down);
            }
            panel.Write(Wire.WakeScreen());
            panel.Write(Wire.Labels());
        }
        void Serve(IPanel panel,CancellationToken token){
            var down=new bool[Wire.WideSlot+1];
            Handshake(panel,token,down);
            using(var connection=CancellationTokenSource.CreateLinkedTokenSource(token)){
                Exception failure=null;
                var reader=new Thread(()=>{
                    try{ReadButtons(panel,down,connection.Token);}
                    catch(Exception e){
                        failure=e;
                        Disarm();
                        connection.Cancel();
                    }
                }){Name="D200H · Buttons",IsBackground=true};
                reader.Start();
                try{WriteDisplay(panel,connection.Token);}
                catch(OperationCanceledException)when(connection.IsCancellationRequested){}
                finally{
                    connection.Cancel();Disarm();
                    reader.Join(); // Never dispose a handle with an active caller.
                }
                if(failure!=null)throw new IOException(failure.Message,failure);
            }
        }
        void Disarm(){
            lock(sync){
                state.Connected=false;state.Ready=state.TestReady=false;painted=null;state.Mask=0;
                CancelWork(reason:"USB session ended.");ResetInputs();Monitor.PulseAll(sync);
            }
        }
        void WriteDisplay(IPanel panel,CancellationToken token){
            var watch=Stopwatch.StartNew();
            var cache=new Dictionary<(Sheet Page,bool ClearWide),byte[]>();
            var apps=new AppRouting();
            Request displayed=null;
            string wideMode=null;
            long sent=0,checkedAt=0,keepAlive=0,writeAfter=0;
            DateTime last=DateTime.UtcNow;
            bool waiting=false,stats=false;
            while(!token.IsCancellationRequested){
                long now=watch.ElapsedMilliseconds;
                if((DateTime.UtcNow-last).TotalSeconds>9)throw new IOException("Reconnecting after a pause.");
                if(now-checkedAt>2000){host.CheckAvailable();checkedAt=now;}
                Request requested=Snapshot().Screen;
                if(requested==displayed&&!waiting&&apps.Due(requested.Document,now)){
                    var route=apps.Observe(host,requested,now);
                    if(route!=null){
                        lock(sync)if(!closed&&state.Screen==requested&&state.Ready&&!state.Test&&state.Mask==0&&
                            active.Count==0&&contacts.Count==0){
                            Move(requested,new Op{Kind="page",Value=route.Id});
                            apps.Applied();
                        }
                        continue;
                    }
                }
                if(displayed!=requested && now>=writeAfter){
                    // A manual resend must also repair a stale wide widget,
                    // even if the requested page still uses the same mode.
                    bool clearWide=wideMode!=requested.Page.Mini||displayed?.Page.Id==requested.Page.Id;
                    var key=(requested.Page,clearWide);
                    if(displayed?.Document!=requested.Document||cache.Count>=8)cache.Clear();
                    if(!cache.TryGetValue(key,out byte[] packet)){
                        packet=ArtworkPacket.Build(requested.Page,host.Reduce,clearWide);
                        cache[key]=packet;
                    }
                    token.ThrowIfCancellationRequested();
                    if(Snapshot().Screen!=requested)continue;
                    panel.Write(Wire.Brightness(requested.Document.Brightness));
                    if(clearWide){
                        panel.Write(Wire.WideBackground());
                        wideMode=null;
                    }
                    Wire.Send(packet,b=>{
                        token.ThrowIfCancellationRequested();
                        panel.Write(b);
                    });
                    displayed=requested;waiting=true;
                    stats=requested.Page.Mini=="stats";
                    sent=keepAlive=watch.ElapsedMilliseconds;last=DateTime.UtcNow;
                    writeAfter=sent+BundleIntervalMs;
                    lock(sync){
                        state.Sent++;state.Bytes=packet.Length;
                        if(state.Screen==displayed)state.Link="Page sent. Clearing earlier button events…";
                    }
                }
                if(waiting && watch.ElapsedMilliseconds-sent>=InputGuardMs){
                    waiting=false;
                    if(Snapshot().Screen!=displayed)continue;
                    if(wideMode!=displayed.Page.Mini){
                        panel.Write(Wire.Clock(DateTime.Now,host.Sample(stats)));
                        wideMode=displayed.Page.Mini;
                        keepAlive=watch.ElapsedMilliseconds;last=DateTime.UtcNow;
                    }
                    lock(sync)if(displayed==state.Screen&&state.Connected&&!closed){
                        painted=displayed;
                        armAfter=elapsed.ElapsedMilliseconds+20;
                    }
                }
                if(!waiting && now-keepAlive>=(stats?1000:2000)){
                    panel.Write(Wire.Clock(DateTime.Now,host.Sample(stats)));
                    keepAlive=watch.ElapsedMilliseconds;last=DateTime.UtcNow;
                }
                token.WaitHandle.WaitOne(12);
            }
        }
        public void Dispose(){
            lock(sync){
                if(closed)return;
                closed=true;inputWatch?.Dispose();CancelWork(reason:"Plugin stopped.");ResetInputs();RetryReleases();
                AssistReleases(true);stop.Cancel();Monitor.PulseAll(sync);
                state.Ready=false;state.Mask=0;
            }
            if(!started||(worker!=Thread.CurrentThread&&worker.Join(650)))stop.Dispose();
            if(started&&commands!=Thread.CurrentThread)commands.Join(650);
            if(hubWorker!=null&&hubWorker!=Thread.CurrentThread)hubWorker.Join(650);
            if(inputWorker!=null&&inputWorker!=Thread.CurrentThread)inputWorker.Join(650);
            lock(sync){
                long deadline=elapsed.ElapsedMilliseconds+650;
                while(helpers>0&&elapsed.ElapsedMilliseconds<deadline)Monitor.Wait(sync,20);
            }
        }
    }
}
