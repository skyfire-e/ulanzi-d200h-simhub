using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace Vovania.Deck
{
    internal static class KeyTiming
    {
        internal const int Fast=20,FastGap=10,DefaultGap=25,TapMax=500,TimedMax=5000,HoldLimit=60000;
        internal static bool Valid(int ms)=>ms>=Fast&&ms<=TimedMax;
    }

    internal sealed class HoldInterrupted : OperationCanceledException
    {
        internal HoldInterrupted(string message):base(message){}
    }

    // One instance per job with a long press. An up event only belongs to
    // this physical contact. The timed mode only uses the health check.
    internal sealed class KeyboardHold : IDisposable
    {
        readonly Func<bool> healthy;
        internal readonly ManualResetEvent Up;
        internal bool Physical=>Up!=null;
        internal KeyboardHold(Func<bool> healthy,bool physical){
            this.healthy=healthy;
            if(physical)Up=new ManualResetEvent(false);
        }
        internal void CheckLive(){
            if(!healthy())throw new HoldInterrupted("USB input stopped.");
        }
        internal void BeforeDown(){
            if(Physical&&Up.WaitOne(0))throw new HoldInterrupted("Button already released.");
            CheckLive();
        }
        public void Dispose()=>Up?.Dispose();
    }

    // Per shortcut, independent of job cancellation. A nonzero Requested
    // value means the native write actually returned an acceptance count.
    internal sealed class KeyDelivery
    {
        internal int Requested,Accepted;
        internal bool Released,Completed,Interrupted;
    }

    // Prepare the native representation once. Release must use the exact
    // scan codes we pressed, even if the user switches keyboard layouts.
    internal abstract class KeyboardOutput<T> where T:struct
    {
        int gapAfter=KeyTiming.DefaultGap;
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly object ownership=new object();
        bool busy,holding;
        void Enter(bool sustained,CancellationToken cancel){
            lock(ownership){
                while(busy){
                    cancel.ThrowIfCancellationRequested();
                    // A previously started macro can reach a key step during
                    // a hold. Never wait seconds and replay it out of context.
                    if(holding)throw new InvalidOperationException("Another keyboard shortcut is being held.");
                    Monitor.Wait(ownership,15);
                }
                cancel.ThrowIfCancellationRequested();
                busy=true;holding=sustained;
                if(sustained)Monitor.PulseAll(ownership);
            }
        }
        long released=-KeyTiming.DefaultGap;
        Stroke[] uncertain=Array.Empty<Stroke>();
        volatile string pending="";
        internal string PendingKeys=>pending;
        protected virtual long Now=>clock.ElapsedMilliseconds;
        protected virtual void Delay(int ms,CancellationToken cancel){
            if(cancel.WaitHandle.WaitOne(ms))cancel.ThrowIfCancellationRequested();
        }
        protected abstract IntPtr ActiveWindow();
        protected abstract bool Matches(IntPtr window,string exe);
        protected abstract bool Down(int vk);
        protected abstract T Translate(Stroke key);
        protected abstract int Write(T[] batch,bool up,out int error);

        static bool Modifier(Stroke k)=>k.Vk>=16&&k.Vk<=18 || k.Vk>=160&&k.Vk<=165 || k.Vk==91||k.Vk==92;
        HashSet<int> Held(Stroke[] chord)
        {
            var held=new HashSet<int>();
            void Family(int generic,int left,int right){
                bool any=false,wantLeft=false,wantRight=false;
                foreach(var k in chord){
                    any|=generic!=0&&k.Vk==generic;
                    wantLeft|=k.Vk==left;wantRight|=k.Vk==right;
                }
                if(any&&(wantLeft||wantRight))
                    throw new FormatException("Use either the generic modifier or its left/right version.");
                bool l=Down(left),r=Down(right);
                bool unknown=!l&&!r&&generic!=0&&Down(generic);
                if(any){
                    if(l||r||unknown)held.Add(generic);
                    return;
                }
                if(unknown||l&&!wantLeft||r&&!wantRight)
                    throw new InvalidOperationException("Release the extra Shift, Ctrl, Alt or Windows key before using this shortcut.");
                if(l)held.Add(left);
                if(r)held.Add(right);
            }
            Family(16,160,161); // Shift
            Family(17,162,163); // Ctrl
            Family(18,164,165); // Alt
            Family(0,91,92);    // Windows has no generic virtual key.
            foreach(var k in chord)if(!Modifier(k)&&Down(k.Vk))
                throw new InvalidOperationException("A shortcut key is already held down. Release it and try again.");
            return held;
        }
        static string Detail(int error)=>error==0?"":" (Win32 "+error+")";
        void Remember(Stroke[] keys){
            uncertain=keys;
            pending=string.Join(", ",keys.Select(k=>k.Vk==13&&k.Extended?"NumEnter":Shortcuts.Name(k.Vk)??("VK "+k.Vk)));
        }
        bool StillDown(int vk){
            if(Down(vk))return true;
            if(vk<16||vk>18)return false;
            int left=160+(vk-16)*2;
            return Down(left)||Down(left+1);
        }
        void CheckRelease(){
            if(uncertain.Length==0)return;
            // Never send a speculative up event after ownership may have
            // changed. A fresh keyboard sample must first show the key up.
            Remember(uncertain.Where(key=>StillDown(key.Vk)).ToArray());
            if(uncertain.Length!=0)throw new InvalidOperationException(
                "Shortcut blocked. Press and release these keys on the keyboard, then try again: "+pending+".");
        }
        void Release(Stroke[] strokes,T[] keys,int done)
        {
            // Only key-down events actually accepted by Windows belong to us.
            var up=keys.Take(done).Reverse().ToArray();
            int error=0;
            try{
                for(int attempt=0;attempt<3;attempt++){
                    int count=Write(up,true,out error);
                    if(count==up.Length){up=Array.Empty<T>();return;}
                    if(count>0)up=up.Skip(count).ToArray();
                }
            }finally{
                if(up.Length!=0)Remember(strokes.Take(up.Length).Reverse().ToArray());
            }
            throw new InvalidOperationException("Windows could not release "+pending+Detail(error)+
                ". Press and release these keys on the keyboard before trying again.");
        }
        void WaitForRelease(int milliseconds,KeyboardHold hold,IntPtr foreground,HashSet<int> borrowed,CancellationToken cancel)
        {
            if(hold==null&&milliseconds<=KeyTiming.TapMax){
                Delay(milliseconds,cancel);
                return;
            }
            // Button-up and cancellation wake the wait immediately. Poll only
            // while holding, so normal taps do not acquire a new timer.
            var watch=Stopwatch.StartNew();
            bool physical=hold?.Physical==true;
            int limit=physical?KeyTiming.HoldLimit:milliseconds;
            var signals=physical?new[]{cancel.WaitHandle,hold.Up}:new[]{cancel.WaitHandle};
            while(true){
                cancel.ThrowIfCancellationRequested();
                if(ActiveWindow()!=foreground)throw new HoldInterrupted("The active window changed.");
                hold?.CheckLive();
                foreach(int vk in borrowed)if(!StillDown(vk))
                    throw new HoldInterrupted("A keyboard modifier was released.");
                long left=limit-watch.ElapsedMilliseconds;
                if(left<=0){
                    if(physical)throw new HoldInterrupted("Hold limit reached.");
                    return;
                }
                if(WaitHandle.WaitAny(signals,(int)Math.Min(15,left))==1)return;
            }
        }
        internal void Send(List<Stroke> chord,int milliseconds,IntPtr foreground,string onlyIn,CancellationToken cancel,
            Action beforeDown=null,KeyDelivery delivery=null,KeyboardHold hold=null)
        {
            bool physical=hold?.Physical==true;
            if(physical ? milliseconds!=0 : !KeyTiming.Valid(milliseconds))
                throw new ArgumentOutOfRangeException(nameof(milliseconds));
            Enter(physical||milliseconds>KeyTiming.TapMax,cancel);
            try{
                long gap=released+gapAfter-Now;
                if(gap>0)Delay((int)gap,cancel);
                cancel.ThrowIfCancellationRequested();
                if(foreground==IntPtr.Zero||foreground!=ActiveWindow())
                    throw new InvalidOperationException("The active window changed or is unavailable. Shortcut skipped.");
                if(!string.IsNullOrEmpty(onlyIn)&&!Matches(foreground,onlyIn))
                    throw new InvalidOperationException("The selected application is not active. Shortcut skipped.");
                CheckRelease();
                var strokes=chord.OrderByDescending(Modifier).ToArray();
                var keys=Array.ConvertAll(strokes,Translate);
                cancel.ThrowIfCancellationRequested();
                if(foreground!=ActiveWindow())
                    throw new InvalidOperationException("The active window changed. Shortcut skipped.");
                int done=0;
                try{
                    hold?.BeforeDown();
                    beforeDown?.Invoke();
                    cancel.ThrowIfCancellationRequested();
                    // Perform the usual single state sample after translation
                    // and dispatch contention. Only a borrowed modifier needs
                    // a second sample. Never release a key owned by the user.
                    var held=Held(strokes);
                    if(strokes.Length==held.Count)throw new InvalidOperationException("All shortcut keys are already held down.");
                    if(held.Count>0){
                        var all=strokes;
                        var send=new Stroke[all.Length-held.Count];
                        var native=new T[send.Length];
                        int n=0;
                        for(int i=0;i<all.Length;i++){
                            if(held.Contains(all[i].Vk))continue;
                            send[n]=all[i];native[n++]=keys[i];
                        }
                        if(!held.SetEquals(Held(all)))
                            throw new InvalidOperationException("Keyboard modifiers changed. Shortcut skipped.");
                        strokes=send;keys=native;
                    }
                    cancel.ThrowIfCancellationRequested();
                    if(foreground!=ActiveWindow())
                        throw new InvalidOperationException("The active window changed. Shortcut skipped.");
                    hold?.BeforeDown();
                    done=Write(keys,false,out int error);
                    if(delivery!=null){delivery.Requested=keys.Length;delivery.Accepted=done;}
                    if(done!=keys.Length)
                        throw new InvalidOperationException("Windows accepted "+done+" of "+keys.Length+
                            " key presses"+Detail(error)+". Check the permissions of SimHub and the active app.");
                    WaitForRelease(milliseconds,hold,foreground,held,cancel);
                    cancel.ThrowIfCancellationRequested();
                }catch(OperationCanceledException){
                    // Preserve cancellation even when the subsequent key-up
                    // fails and its error must be reported to the driver.
                    if(done>0&&delivery!=null)delivery.Interrupted=true;
                    throw;
                }finally{
                    if(done>0){
                        try{Release(strokes,keys,done);if(delivery!=null)delivery.Released=true;}
                        finally{
                            released=Now;
                            gapAfter=milliseconds==KeyTiming.Fast?KeyTiming.FastGap:KeyTiming.DefaultGap;
                        }
                    }
                }
            }finally{
                lock(ownership){busy=holding=false;Monitor.PulseAll(ownership);}
            }
        }
    }
}
