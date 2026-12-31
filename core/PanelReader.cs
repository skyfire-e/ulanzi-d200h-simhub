using System;
using System.IO;
using System.Threading;

namespace Vovania.Deck
{
    internal sealed partial class Engine
    {
        // The device supplies edges without a timestamp or a page number.
        // Bound each edge by the last empty read and its observation here.
        // A slow write must never manufacture extra time for a hold.
        const int MaxReadGapMs=150;
        void ReadButtons(IPanel panel,bool[] down,CancellationToken cancel)
        {
            long empty=elapsed.ElapsedMilliseconds;
            DateTime last=DateTime.UtcNow;
            bool draining=true,gap=false;
            while(!cancel.IsCancellationRequested){
                long testAtRead=Volatile.Read(ref testGeneration);
                long startedAt=elapsed.ElapsedMilliseconds;
                var report=panel.Read(draining?0:10);
                lock(sync){
                    if(closed||!state.Connected||cancel.IsCancellationRequested)return;
                    long now=elapsed.ElapsedMilliseconds;
                    DateTime utc=DateTime.UtcNow;
                    if((utc-last).TotalSeconds>9)throw new IOException("Reconnecting after a pause.");
                    last=utc;
                    if(now-empty>MaxReadGapMs&&!gap){
                        gap=true;
                        state.InputGaps++;state.Ready=state.TestReady=false;state.Mask=0;testDown=0;
                        AbortHolds("USB input paused.");ResetInputs();
                        state.Link="USB input paused. Clearing buffered button events…";
                        state.Result="Input gap. Pending holds cancelled.";
                    }
                    Interlocked.Exchange(ref lastReadAt,now);
                    // Continue tracking physical up/down pairs while inhibited.
                    // A button held through an update requires a real release.
                    if(report!=null){
                        Receive(report,painted,down,empty,now);
                        draining=true;
                        continue;
                    }
                    draining=false;
                    if(gap){
                        armAfter=now+20;gap=false;
                        empty=now;
                        continue;
                    }
                    empty=startedAt;
                    if(state.Test&&!state.TestReady&&testAtRead==testGeneration){
                        testDown=0;state.TestReady=true;
                        state.Last="Press and release each button.";
                        Monitor.PulseAll(sync);
                    }
                    if(!state.Ready&&painted!=null&&painted==state.Screen&&startedAt>=armAfter){
                        state.Ready=true;
                        state.Link="Page sent. Actions enabled.";
                        Monitor.PulseAll(sync);
                    }
                }
            }
        }
    }
}
