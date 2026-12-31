using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Vovania.Deck;
using static Tests;

internal static class KeyboardTests
{
    static readonly IntPtr target=new IntPtr(10);
    internal sealed class Probe : KeyboardOutput<Stroke>
    {
        internal readonly List<string> writes=new List<string>();
        internal readonly List<int> waits=new List<int>();
        internal readonly List<int> samples=new List<int>();
        internal readonly Queue<int> results=new Queue<int>();
        internal readonly HashSet<int> physical=new HashSet<int>();
        internal IntPtr active=target;
        internal long tick;
        internal Action prepare,waiting;
        internal Action<bool> written;
        internal Action<int> onSample;
        protected override long Now=>tick;
        protected override void Delay(int ms,CancellationToken cancel){
            waits.Add(ms);waiting?.Invoke();cancel.ThrowIfCancellationRequested();tick+=ms;
        }
        protected override IntPtr ActiveWindow()=>active;
        protected override bool Matches(IntPtr window,string exe)=>window==target&&exe=="game.exe";
        protected override bool Down(int vk){samples.Add(vk);onSample?.Invoke(vk);return physical.Contains(vk);}
        protected override Stroke Translate(Stroke key){prepare?.Invoke();return key;}
        protected override int Write(Stroke[] batch,bool up,out int error){
            writes.Add((up?"up ":"down ")+string.Join("+",batch.Select(k=>k.Vk.ToString()+(k.Extended?"e":""))));
            written?.Invoke(up);
            int count=results.Count==0?batch.Length:results.Dequeue();
            error=count<batch.Length?123:0;
            return count;
        }
        internal void Tap(string chord,int ms=70,string exe=null,CancellationToken cancel=default(CancellationToken)){
            Send(Shortcuts.Parse(chord),ms,target,exe,cancel);
        }
    }
    static void Reject<T>(Action run,string part="") where T:Exception{
        try{run();}
        catch(T e){Check(e.Message.Contains(part),"unexpected keyboard error "+e.Message);return;}
        throw new Exception("Expected keyboard error "+typeof(T).Name);
    }
    internal static void Test()
    {
        ModifierChanges();
        RecordedKeys();
        var tap=new Probe();
        tap.Tap("F1+Shift",70,"game.exe");
        tap.Tap("F1+Shift",30);
        Check(tap.writes.SequenceEqual(new[]{"down 16+112","up 112+16","down 16+112","up 112+16"}),"modifier first and reverse release");
        Check(tap.waits.SequenceEqual(new[]{70,25,30}),"one gap between taps");
        tap.tick+=23;tap.Tap("Ctrl+Down",500);
        Check(tap.waits.TakeLast(2).SequenceEqual(new[]{2,500})&&tap.writes.Last()=="up 40e+17","only remaining gap and extended key");
        tap.tick+=200;tap.Tap("Ctrl+Shift+S");
        Check(tap.waits.Count==6&&tap.waits.Last()==70,"no idle penalty");
        Reject<ArgumentOutOfRangeException>(()=>tap.Tap("F1",19));
        Reject<ArgumentOutOfRangeException>(()=>tap.Tap("F1",5001));

        var stale=new Probe();
        stale.Tap("F1",100);
        Reject<TimeoutException>(()=>stale.Send(Shortcuts.Parse("F2"),70,target,null,CancellationToken.None,
            ()=>{if(stale.tick>=125)throw new TimeoutException();}));
        Check(stale.writes.Count==2,"deadline rechecked after the release gap, before a new key-down");

        var block=new Probe();
        Reject<InvalidOperationException>(()=>block.Send(Shortcuts.Parse("A"),70,IntPtr.Zero,null,CancellationToken.None));
        Reject<InvalidOperationException>(()=>block.Tap("F1",70,"other.exe"),"application");
        block.active=IntPtr.Zero;
        Reject<InvalidOperationException>(()=>block.Tap("F1"),"window");
        block.active=target;block.prepare=()=>block.active=new IntPtr(11);
        Reject<InvalidOperationException>(()=>block.Tap("F1"),"window");
        Check(block.writes.Count==0,"missing, wrong or changed target blocks all key-down events");
        var switched=new Probe();
        Reject<InvalidOperationException>(()=>switched.Send(Shortcuts.Parse("F1"),70,target,"game.exe",
            CancellationToken.None,()=>switched.active=new IntPtr(11)),"window");
        Check(switched.writes.Count==0,"focus can change while waiting for the dispatch lock");
        var lost=new Probe();lost.waiting=()=>lost.active=IntPtr.Zero;
        lost.Tap("Shift+F2");
        Check(lost.writes.Last()=="up 113+16","focus loss during a pulse cannot block key-up events");
        foreach(int vk in new[]{112,17,162,163,18,164,165,91,92}){
            var p=new Probe();p.physical.Add(vk);
            Reject<InvalidOperationException>(()=>p.Tap("Shift+F1"));
            Check(p.writes.Count==0,"no incomplete shortcut with held key "+vk);
        }
        foreach(int vk in new[]{16,160,161}){
            var p=new Probe();p.physical.Add(vk);
            p.Tap("Shift+F1");
            Check(p.writes.SequenceEqual(new[]{"down 112","up 112"}),"physical Shift stays down");
            Reject<InvalidOperationException>(()=>p.Tap("Shift"));
        }
        var sides=new Probe();sides.physical.Add(163);
        Reject<InvalidOperationException>(()=>sides.Tap("LCtrl+A"));
        sides.Tap("RCtrl+A");
        Check(sides.writes.SequenceEqual(new[]{"down 65","up 65"}),"explicit modifier sides");
        Reject<FormatException>(()=>sides.Tap("Ctrl+RCtrl+A"));
        sides.physical.Clear();sides.Tap("RCtrl+NumEnter");
        Check(sides.writes.Last()=="up 13e+163e","extended right Ctrl and numpad Enter");

        var partial=new Probe();
        partial.results.Enqueue(2);partial.results.Enqueue(1);
        Reject<InvalidOperationException>(()=>partial.Tap("Ctrl+Alt+T"),"Win32 123");
        Check(partial.writes.SequenceEqual(new[]{"down 17+18+84","up 18+17","up 17"})&&partial.waits.Count==0,
            "partial down unwinds immediately and retries only the outstanding release");
        var rejected=new Probe();rejected.results.Enqueue(0);
        Reject<InvalidOperationException>(()=>rejected.Tap("Shift+F1"),"0 of 2");
        Check(rejected.writes.Count==1,"rejected key down is never repeated");
        var stuck=new Probe();
        foreach(int n in new[]{2,1,0,0})stuck.results.Enqueue(n);
        Reject<InvalidOperationException>(()=>stuck.Tap("Shift+F1"),"release");
        Check(stuck.writes.SequenceEqual(new[]{"down 16+112","up 112+16","up 16","up 16"}),"bounded release recovery");
        stuck.physical.Add(160);
        Reject<InvalidOperationException>(()=>stuck.Tap("Shift+F2"),"Shift");
        Check(stuck.writes.Count==4,"an unresolved Shift must not be borrowed for a new chord");
        stuck.physical.Clear();stuck.Tap("Shift+F3");
        Check(stuck.writes.TakeLast(2).SequenceEqual(new[]{"down 16+114","up 114+16"}),"only the new chord after release");

        using(var cancel=new CancellationTokenSource()){
            var p=new Probe();p.waiting=cancel.Cancel;
            Reject<OperationCanceledException>(()=>p.Tap("Ctrl+Alt+T",cancel:cancel.Token));
            Check(p.writes.SequenceEqual(new[]{"down 17+18+84","up 84+18+17"}),"cancellation releases all owned keys");
            Reject<OperationCanceledException>(()=>p.Tap("B",cancel:cancel.Token));
            Check(p.writes.Count==2,"pre-cancelled press sends nothing");
            p.waiting=null;p.Tap("C");
            Check(p.writes.Last()=="up 67","next press works after cancellation");
        }
        using(var cancel=new CancellationTokenSource()){
            var p=new Probe();p.Tap("A");p.waiting=cancel.Cancel;
            Reject<OperationCanceledException>(()=>p.Tap("B",cancel:cancel.Token));
            Check(p.writes.Count==2,"cancellation between presses sends no second chord");
        }
        using(var cancel=new CancellationTokenSource()){
            var p=new Probe();p.prepare=cancel.Cancel;
            Reject<OperationCanceledException>(()=>p.Tap("Shift+F1",cancel:cancel.Token));
            Check(p.writes.Count==0,"cancellation while preparing a shortcut sends nothing");
        }
        Console.WriteLine("Keyboard focus, modifiers, timing, partial sends, release recovery and cancellation OK.");
    }
    static void ModifierChanges(){
        var idle=new Probe();
        idle.Tap("Shift+F1",20);
        Check(idle.samples.Count==12&&idle.samples.Distinct().Count()==12&&idle.waits.SequenceEqual(new[]{20}),
            "no extra sampling or delay on a normal gearbox tap");
        var cleared=new Probe();cleared.physical.Add(160);
        cleared.prepare=()=>cleared.physical.Clear();
        cleared.Tap("Shift+F1");
        Check(cleared.writes.SequenceEqual(new[]{"down 16+112","up 112+16"}),"released Shift must not turn Shift+F1 into F1");
        var extra=new Probe();
        Reject<InvalidOperationException>(()=>extra.Send(Shortcuts.Parse("Shift+F1"),70,target,null,
            CancellationToken.None,()=>extra.physical.Add(162)),"extra");
        Check(extra.writes.Count==0,"unexpected Ctrl while waiting for dispatch");
        var held=new Probe();
        held.Send(Shortcuts.Parse("Shift+F2"),70,target,null,CancellationToken.None,()=>held.physical.Add(161));
        Check(held.writes.SequenceEqual(new[]{"down 113","up 113"}),"cannot release a modifier that the driver now holds");
        var changed=new Probe();changed.physical.Add(160);
        changed.onSample=vk=>{if(vk==112)changed.physical.Clear();};
        Reject<InvalidOperationException>(()=>changed.Tap("Shift+F1"),"modifiers changed");
        Check(changed.writes.Count==0,"a borrowed Shift released between samples cannot produce a bare function key");
        var added=new Probe();added.prepare=()=>added.physical.Add(112);
        Reject<InvalidOperationException>(()=>added.Tap("Shift+F1"),"already held");
        Check(added.writes.Count==0,"a newly pressed main key belongs to the user");
    }
    static void RecordedKeys(){
        bool? keyed=Shortcuts.ExtendedEnter(0x100,13,1L<<24);
        bool? plain=Shortcuts.ExtendedEnter(0x104,13,1L<<29);
        Check(keyed==true&&plain==false&&Shortcuts.ExtendedEnter(0x101,13,0)==null&&
            Shortcuts.ExtendedEnter(0x100,112,0)==null,"VK_RETURN requires its own key-down message");
        var number=Shortcuts.Recorded(13,keyed,vk=>vk==163);
        var main=Shortcuts.Recorded(13,plain,vk=>vk==162);
        Check(number=="RCtrl+NumEnter"&&main=="LCtrl+Enter","two Enter keys and both Ctrl keys are distinct");
        var keyboard=new Probe();keyboard.Tap(number);keyboard.Tap(main);
        Check(keyboard.writes.SequenceEqual(new[]{"down 163e+13e","up 13e+163e","down 162+13","up 13+162"}),
            "recorded right Ctrl and keypad Enter round trip through dispatch");
        Check(Shortcuts.Recorded(113,null,vk=>vk==161||vk==164)=="RShift+LAlt+F2"&&
            Shortcuts.Recorded(65,null,vk=>vk==92)=="RWin+A","side-specific modifier names");
        Reject<FormatException>(()=>Shortcuts.Recorded(13,null,vk=>false),"Choose Enter");
        Reject<FormatException>(()=>Shortcuts.Recorded(255,null,vk=>false),"manually");
        var stuck=new Probe();
        foreach(int n in new[]{1,0,0,0})stuck.results.Enqueue(n);
        Reject<InvalidOperationException>(()=>stuck.Tap("NumEnter"),"NumEnter");
        Check(stuck.PendingKeys=="NumEnter","key release warning identifies numeric keypad Enter");
    }
}
