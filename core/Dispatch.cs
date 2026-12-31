using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Vovania.Deck
{
    internal sealed partial class Engine
    {
        // Keep racing taps in USB order on a dedicated lane. Slow app
        // launches, file validation and explicit waits must not stall it.
        const int QuickLimit=6,MaxTapAgeMs=500;
        readonly Queue<Work> taps=new Queue<Work>(),hubCalls=new Queue<Work>();
        Thread hubWorker;
        readonly HashSet<Work> active=new HashSet<Work>();
        Work returning,longShortcut;
        long lastReadAt;
        bool ReaderHealthy()=>elapsed.ElapsedMilliseconds-Interlocked.Read(ref lastReadAt)<=MaxReadGapMs;
        void EndShortcut(int slot){
            var job=longShortcut;
            if(job?.Hold?.Physical!=true||job.Slot!=slot)return;
            job.Hold.Up.Set();
            longShortcut=null;
        }
        void RepeatedDown(int slot,long now){
            var job=longShortcut;
            if(job?.Hold?.Physical!=true||job.Slot!=slot)return;
            if(now-job.LastDown>MaxReadGapMs){
                // If up was lost, do not join two presses into one long hold.
                job.Reason="Repeated press without a release.";
                job.Source.Cancel();longShortcut=null;
            }else job.LastDown=now;
        }
        void AbortHolds(string reason){
            foreach(var job in active)if(job.Hold!=null){
                job.Reason=reason;job.Source.Cancel();
            }
            longShortcut=null;
        }
        void Finish(Work job){
            if(returning==job)returning=null;
            if(longShortcut==job)longShortcut=null;
            active.Remove(job);
            state.Pending=active.Count;
            job.Hold?.Dispose();
            job.Source.Dispose();
        }
        sealed class ExpiredTap : Exception {}
        sealed class Work
        {
            internal Request Origin;
            internal int Slot;
            internal KeyDef Key;
            internal KeyboardHold Hold;
            internal string Reason;
            internal bool Quick,Launcher,Submitted,SentKeys,PulseInterrupted;
            internal IntPtr? Focus;
            internal long Earliest,LastDown;
            internal readonly CancellationTokenSource Source=new CancellationTokenSource();
        }

        // All changes to the queue and work set take place under sync. These
        // tokens only have private cancellation waiters, no host callbacks.
        void CancelWork(bool pageChange=false,Work except=null,string reason=null){
            returning=null;
            foreach(var job in active){
                if(job==except)continue;
                // Keep a captured shortcut or AB9 selection when the user
                // taps Back immediately. Both are still subject to expiry.
                // Arbitrary SimHub actions can navigate, so cancel pending ones.
                if(pageChange&&(job.Launcher||job.Quick&&!job.Key.Steps[0].LongPress&&(job.Submitted||
                    job.Key.Steps[0].Kind=="keys"||job.Key.Steps[0].Kind=="ab9")))continue;
                if(job.Hold!=null&&job.Reason==null)job.Reason=pageChange?"Page changed.":reason;
                job.Source.Cancel();
                if(longShortcut==job)longShortcut=null;
            }
            DiscardCancelled(taps);
            DiscardCancelled(hubCalls);
            Monitor.PulseAll(sync);
        }
        void DiscardCancelled(Queue<Work> queue){
            for(int i=queue.Count;i>0;i--){
                var job=queue.Dequeue();
                if(!job.Source.IsCancellationRequested){queue.Enqueue(job);continue;}
                RecordCancellation(job);Finish(job);
            }
            state.Pending=active.Count;
        }
        static bool IsPage(Op s)=>s.Kind=="page"||s.Kind=="once"||s.Kind=="back";
        void Skip(int slot,string why){
            state.Skipped++;state.Result=Caption(slot)+" · "+why;
        }
        void Dispatch(Request origin,int slot,KeyDef key,IntPtr? focus,long earliest){
            if(key.Steps.Count==0)return;
            if(unresolved.Count!=0&&key.Steps.Any(s=>s.Kind=="input"&&unresolved.ContainsKey(s.Value))){
                Skip(slot,"SimHub release pending. Open Diagnostics.");return;
            }
            var first=key.Steps[0];
            bool single=key.Steps.Count==1;
            if(single && IsPage(first)){
                try{Commands.Validate(origin.Document,first,host);}
                catch(FormatException e){Failed(slot,e.Message);return;}
                Move(origin,first);return;
            }
            if(returning!=null||heldReturn!=null){Skip(slot,"return already pending");return;}
            if(single&&first.Kind=="hold"){
                try{
                    Commands.Validate(origin.Document,first,host);
                    PressInput(slot,first.Value,earliest,once?origin:null);
                }catch(FormatException e){Failed(slot,e.Message);}
                return;
            }
            bool quick=single&&(first.Kind=="keys"||first.Kind=="hub"||first.Kind=="input"||first.Kind=="ab9");
            // Never replay another shortcut seconds later, or combine a new
            // key with the modifiers that an exit/tow button still owns.
            if(longShortcut!=null&&key.Steps.Any(s=>s.Kind=="keys")){
                Skip(slot,"another keyboard shortcut is being held");return;
            }
            var queue=first.Kind=="keys"?taps:hubCalls;
            if(quick && queue.Count>=QuickLimit){Skip(slot,"command queue is full");return;}
            if(!quick && active.Any(x=>x.Key==key&&!x.Source.IsCancellationRequested)){
                Skip(slot,"macro already running");return;
            }
            if(!quick && active.Count(x=>!x.Quick)>=13){Skip(slot,"macro limit reached");return;}
            if(!focus.HasValue&&key.Steps.Any(step=>step.Kind=="keys")){
                try{focus=host.Foreground();}
                catch(Exception e){Failed(slot,e.Message);return;}
            }
            var job=new Work{Origin=origin,Slot=slot,Key=key,Focus=focus,Quick=quick,Earliest=earliest,
                Launcher=key.Steps.All(s=>s.Kind=="app"||s.Kind=="wait")};
            if(key.Steps.Any(s=>s.LongPress)){
                job.Hold=new KeyboardHold(ReaderHealthy,first.HoldWhilePressed);
                job.LastDown=elapsed.ElapsedMilliseconds;
            }
            if(single&&first.LongPress)longShortcut=job;
            // Move clears this reservation on an actual page change. A
            // no-op navigation step must still consume the single action.
            if(once)returning=job;
            active.Add(job);state.Pending=active.Count;
            if(quick){
                if(queue==hubCalls&&hubWorker==null){
                    hubWorker=new Thread(()=>CommandLoop(hubCalls)){Name="D200H · SimHub actions",IsBackground=true};
                    hubWorker.Start();
                }
                queue.Enqueue(job);Monitor.PulseAll(sync);
            }else Task.Run(()=>Execute(job));
        }
        void CommandLoop(Queue<Work> queue){
            while(true){
                Work job;
                lock(sync){
                    while(queue.Count==0&&!closed)Monitor.Wait(sync);
                    if(queue.Count==0)return;
                    job=queue.Dequeue();
                }
                Execute(job);
            }
        }
        void RecordKeys(Work job,KeyDelivery delivery){
            // Run after key-up so taking the engine lock cannot stretch a pulse.
            if(delivery.Requested==0)return;
            lock(sync){
                if(delivery.Accepted==0){state.RejectedShortcuts++;return;}
                job.SentKeys=true;
                if(delivery.Accepted!=delivery.Requested)state.PartialShortcuts++;
                else {
                    state.AcceptedShortcuts++;
                    if(delivery.Completed)state.Pulses++;
                    else if(delivery.Interrupted){state.InterruptedShortcuts++;job.PulseInterrupted=true;}
                }
                if(!delivery.Released)state.FailedKeyReleases++;
            }
        }
        void RecordCancellation(Work job){
            state.Cancelled++;
            if(job.SentKeys){
                state.CancelledAfterKeys++;
                state.KeyNotice=Caption(job.Slot)+" · cancelled after Windows accepted input. "+
                    (job.Reason==null?"":job.Reason+" ")+"Check the game before retrying.";
                state.Result=state.KeyNotice;
            }else if(job.Key.Steps.Any(s=>s.Kind=="keys")){
                state.CancelledBeforeKeys++;
                if(job.Reason!=null)state.Result=Caption(job.Slot)+" · skipped. "+job.Reason;
            }
        }
        void Execute(Work job){
            var token=job.Source.Token;
            var origin=job.Origin;
            // The first external effect has the same freshness limit for a
            // macro as for a single tap. Only planned delays earn extra time.
            long allowance=0;
            void CheckAge(){
                token.ThrowIfCancellationRequested();
                if(!job.Submitted&&elapsed.ElapsedMilliseconds-job.Earliest>MaxTapAgeMs+allowance)throw new ExpiredTap();
            }
            void Submit(){
                lock(sync){CheckAge();job.Submitted=true;}
            }
            try{
                CheckAge();
                var pointer=origin;
                int missing=0;
                string outcome="macro finished";
                if(job.Key.Steps.Count==1&&job.Key.Steps[0].Kind=="ab9"){
                    var step=job.Key.Steps[0];
                    Commands.Validate(origin.Document,step,host);
                    outcome=Gearbox.Select(host,step.Value,token,()=>{
                        lock(sync){Submit();state.Ab9Requests++;}
                    });
                    lock(sync)state.Ab9Matches++;
                }else missing=Commands.Run(origin.Document,job.Key,host,step=>{
                    lock(sync){
                        CheckAge();
                        if(pointer!=state.Screen)throw new OperationCanceledException();
                        Move(pointer,step,job);
                        // Back on Home and selecting the current page can be
                        // no-ops. The first real action must still be fresh.
                        if(pointer!=state.Screen)job.Submitted=true;
                        pointer=state.Screen;
                    }
                },token,job.Focus,origin.Page.OnlyIn,delivery=>RecordKeys(job,delivery),Submit,name=>PulseInput(name,Submit),
                    ms=>{CheckAge();allowance+=ms;},job.Hold);
                lock(sync){
                    // A skipped optional step must not cause a stale return
                    // from a one-action page.
                    CheckAge();
                    state.Completed++;
                    if(job.Key.Steps.Count==1){
                        switch(job.Key.Steps[0].Kind){
                            case "keys":outcome="sent to Windows";break;
                            case "input":case "hub":outcome="requested from SimHub";break;
                            case "app":outcome=job.Key.Steps[0].IsHub?"SimHub already running":"launch requested";break;
                            case "url":outcome="link opened";break;
                        }
                    }
                    if(missing>0){state.Omitted+=missing;outcome="optional apps skipped · "+missing;}
                    state.Result=Caption(job.Slot)+" · "+outcome;
                    if(returning==job)Move(origin,new Op{Kind="back"},job);
                }
            }catch(ExpiredTap){lock(sync)Skip(job.Slot,"expired before dispatch");}
            catch(OperationCanceledException e){
                lock(sync){
                    if(e is HoldInterrupted)job.Reason=e.Message;
                    RecordCancellation(job);
                }
            }
            catch(Exception e){
                if(job.PulseInterrupted)lock(sync)RecordCancellation(job);
                Failed(job.Slot,e.Message);
            }
            finally{
                lock(sync)Finish(job);
            }
        }
    }
}
