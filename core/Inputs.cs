using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Vovania.Deck
{
    internal sealed partial class Engine
    {
        // SimHub may synchronously run other plugins when an input changes.
        // Never invoke it from the HID reader or with the engine lock held.
        const int HoldLimitMs=60000,ReleaseDelayMs=100,MaxParallelReleases=2;
        sealed class Contact
        {
            internal string Name,Failure;
            internal int Slot;
            internal Request ReturnFrom;
            internal long Earliest;
            internal bool Released,Started,Pressed,Raw,Retrying;
        }
        sealed class Edge
        {
            internal Contact Key;
            internal bool Down,Retry;
            internal long Queued,Started;
        }
        readonly List<Contact> contacts=new List<Contact>();
        readonly List<Edge> edges=new List<Edge>();
        readonly Dictionary<string,Edge> inFlight=new Dictionary<string,Edge>(StringComparer.OrdinalIgnoreCase);
        int helpers;
        Timer inputWatch;
        readonly Dictionary<string,Contact> unresolved=new Dictionary<string,Contact>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> pulsing=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Thread inputWorker;
        Contact heldReturn;
        void InputStatus(PanelStatus copy){
            long now=elapsed.ElapsedMilliseconds;
            copy.SlowInputs=0;copy.PendingReleases=unresolved.Count;
            foreach(var edge in inFlight.Values)if(now-edge.Started>MaxTapAgeMs)copy.SlowInputs++;
            foreach(var contact in contacts)
                if(contact.Started&&contact.Released&&!unresolved.ContainsKey(contact.Name))copy.PendingReleases++;
        }
        static bool SameInput(Contact key,string name)=>string.Equals(key.Name,name,StringComparison.OrdinalIgnoreCase);
        void PulseInput(string name,Action submit){
            // Registration is an external, possibly blocking callback. Only
            // commit the press once registration has finished.
            (host as IInputRegistry)?.Register(name);
            lock(sync){
                if(unresolved.ContainsKey(name)||contacts.Any(c=>SameInput(c,name))||pulsing.Contains(name))
                    throw new InvalidOperationException("SimHub input is busy or awaiting release.");
                submit();pulsing.Add(name);
            }
            try{host.HubInput(name);}
            finally{lock(sync)pulsing.Remove(name);}
        }
        void PressInput(int slot,string name,long earliest,Request back=null,bool raw=false){
            if(edges.Count>=48){Skip(slot,"SimHub input queue is full");return;}
            if(unresolved.ContainsKey(name)){Skip(slot,"SimHub release pending. Open Diagnostics.");return;}
            if(pulsing.Contains(name)||contacts.Any(c=>!c.Released&&SameInput(c,name))){
                Skip(slot,"SimHub input already held");return;
            }
            if(inputWorker==null){
                inputWorker=new Thread(InputLoop){Name="D200H · SimHub inputs",IsBackground=true};
                inputWorker.Start();
                inputWatch=new Timer(WatchInputs,null,50,50);
            }
            var key=new Contact{Slot=slot,Name=name,ReturnFrom=back,Earliest=earliest,Raw=raw};
            if(back!=null)heldReturn=key;
            contacts.Add(key);
            edges.Add(new Edge{Key=key,Down=true});Monitor.PulseAll(sync);
        }
        void EndContact(Contact key){
            if(key.Released)return;
            key.Released=true;
            edges.Add(new Edge{Key=key,Queued=elapsed.ElapsedMilliseconds});Monitor.PulseAll(sync);
        }
        void ReleaseInputs(int slot){
            foreach(var key in contacts)if(key.Slot==slot)EndContact(key);
        }
        void ResetInputs(bool abort=true){
            Array.Clear(guarded,0,guarded.Length);
            heldReturn=null;
            // Keep physical Button01–13 pairs on ordinary navigation. Named
            // holds belong to the old page, even if named "Button01". Never
            // discard an up for a down already handed to the host.
            bool Keep(Contact key)=>key.Started||!abort&&key.Raw;
            edges.RemoveAll(edge=>!Keep(edge.Key));
            contacts.RemoveAll(key=>!Keep(key));
            foreach(var key in contacts)EndContact(key);
        }
        internal void RetryReleases(){
            lock(sync){
                foreach(var key in unresolved.Values){
                    if(key.Retrying)continue;
                    key.Retrying=true;
                    edges.Add(new Edge{Key=key,Retry=true,Queued=elapsed.ElapsedMilliseconds});
                }
                Monitor.PulseAll(sync);
            }
        }
        // Most events stay on the original FIFO. The timer never calls
        // SimHub. If that worker stalls, at most two helpers may take overdue
        // releases for other names whose press callbacks have returned.
        // Shutdown stops the timer and drains eligible releases right away.
        void WatchInputs(object unused){
            lock(sync){
                if(closed)return;
                long now=elapsed.ElapsedMilliseconds;
                foreach(var key in contacts){
                    if(key.Released||now-key.Earliest<HoldLimitMs)continue;
                    EndContact(key);
                    state.Mask&=~(1<<key.Slot);
                    Skip(key.Slot,"held input released after 60 seconds");
                }
                AssistReleases(false);
            }
        }
        Edge Claim(int index){
            var edge=edges[index];edges.RemoveAt(index);
            edge.Started=elapsed.ElapsedMilliseconds;
            inFlight.Add(edge.Key.Name,edge);
            return edge;
        }
        void AssistReleases(bool closing){
            if(!closing&&inFlight.Count==0)return;
            long now=elapsed.ElapsedMilliseconds;
            while(helpers<MaxParallelReleases){
                int index=edges.FindIndex(e=>!e.Down&&(e.Retry||e.Key.Pressed)&&
                    !inFlight.ContainsKey(e.Key.Name)&&(closing||now-e.Queued>=ReleaseDelayMs));
                if(index<0)return;
                var edge=Claim(index);
                helpers++;
                bool queued=false;
                try{queued=ThreadPool.QueueUserWorkItem(_=>ProcessEdge(edge,true));}
                catch(Exception e){Failed(edge.Key.Slot,"Could not schedule a release. "+e.Message);}
                if(!queued){
                    helpers--;inFlight.Remove(edge.Key.Name);edges.Insert(index,edge);
                    return;
                }
            }
        }
        void InputLoop(){
            while(true){
                Edge edge;
                lock(sync){
                    while(true){
                        if(edges.Count==0&&closed)return;
                        int index=edges.FindIndex(e=>!inFlight.ContainsKey(e.Key.Name));
                        if(index>=0){edge=Claim(index);break;}
                        Monitor.Wait(sync);
                    }
                }
                ProcessEdge(edge,false);
            }
        }
        void ProcessEdge(Edge edge,bool helper){
            var contact=edge.Key;
            try{
                if(edge.Retry){ReleaseContact(contact);return;}
                if(edge.Down){StartContact(contact);return;}
                bool released=contact.Pressed&&ReleaseContact(contact);
                lock(sync){
                    contacts.Remove(contact);
                    if(heldReturn==contact){
                        heldReturn=null;
                        if(released)Move(contact.ReturnFrom,new Op{Kind="back"});
                    }
                }
            }finally{
                lock(sync){
                    inFlight.Remove(contact.Name);
                    if(helper)helpers--;
                    if(closed)AssistReleases(true);
                    Monitor.PulseAll(sync);
                }
            }
        }
        void StartContact(Contact contact){
            try{(host as IInputRegistry)?.Register(contact.Name);}
            catch(Exception e){
                lock(sync)if(contacts.Contains(contact))Failed(contact.Slot,e.Message);
                return;
            }
            lock(sync){
                // Registration may have outlasted the page or the tap.
                if(!contacts.Contains(contact)||closed)return;
                if(unresolved.ContainsKey(contact.Name)){
                    Skip(contact.Slot,"SimHub release pending. Open Diagnostics.");return;
                }
                if(elapsed.ElapsedMilliseconds-contact.Earliest>MaxTapAgeMs){
                    Skip(contact.Slot,"SimHub input expired");return;
                }
                contact.Started=true;
            }
            try{
                host.InputState(contact.Name,true);
                lock(sync){
                    contact.Pressed=true;state.InputDown++;
                    if(!contact.Raw)state.Result=Caption(contact.Slot)+" · SimHub input pressed";
                }
            }catch(Exception e){
                // A callback can throw after changing the host's state.
                Failed(contact.Slot,e.Message);
                ReleaseContact(contact);
            }
        }
        bool ReleaseContact(Contact contact){
            for(int attempt=0;;attempt++){
                try{
                    host.InputState(contact.Name,false);
                    lock(sync){
                        state.InputUp++;
                        bool recovered=unresolved.Remove(contact.Name);
                        state.UnreleasedInputs=unresolved.Count;
                        if(recovered){
                            if(state.Fault==contact.Failure)state.Fault="";
                            state.Result="SimHub input release recovered.";
                        }
                        else if(!contact.Raw)state.Result=Caption(contact.Slot)+" · SimHub input released";
                    }
                    return true;
                }catch(Exception e){
                    if(attempt==2){
                        lock(sync){
                            unresolved[contact.Name]=contact;contact.Retrying=false;
                            state.UnreleasedInputs=unresolved.Count;
                            Failed(contact.Slot,"SimHub input release failed. "+e.Message);
                            contact.Failure=state.Fault;
                        }
                        return false;
                    }
                    Thread.Sleep(15);
                }
            }
        }
    }
}
