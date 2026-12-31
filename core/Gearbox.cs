using System;
using System.Linq;
using System.Threading;
using System.Diagnostics;

namespace Vovania.Deck
{
    // Full public action names and invariant property labels are defined by
    // AZOM's Integration/SimHubRegistrar.cs. Vovania uses its own icon order.
    internal static class Gearbox
    {
        internal const string PageId="uJZ3soT9s6jN9Jd4";
        internal const string Connected="MozaPlugin.AZOM.Ab9Connected";
        internal const string LayoutName="MozaPlugin.AZOM.Ab9Layout";
        internal sealed class Mode
        {
            internal readonly string Id,Label;
            internal Mode(string id,string label){Id=id;Label=label;}
            internal string Action=>LayoutName+Id;
        }
        internal static readonly Mode[] Modes={
            new Mode("Sequential","Sequential"),
            new Mode("5R1","5+R Layout 1"),new Mode("5R2","5+R Layout 2"),
            new Mode("6R1","6+R Layout 1"),new Mode("6R2","6+R Layout 2"),
            new Mode("7R1","7+R Layout 1"),new Mode("7R2","7+R Layout 2"),
            new Mode("R5","R+5 Layout"),new Mode("R6","R+6 Layout"),new Mode("R8","R+8 Layout")
        };
        static readonly Lazy<Sheet> template=new Lazy<Sheet>(()=>Layout.Preset().Find(PageId));
        internal static Mode Find(string id)=>Modes.FirstOrDefault(m=>m.Id==id);
        static string Shortcut(int i)=>"Shift+F"+(i+1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        internal static bool? IsDirect(Sheet page){
            if(page?.Id!=PageId||page.Profile!="Vovania")return null;
            // Do not infer the binding from the number of a function key
            // alone. A moved or edited button requires an explicit choice.
            bool? direct=null;
            for(int i=0;i<Modes.Length;i++){
                var k=page.Keys[i];
                if(k.Icon!=template.Value.Keys[i].Icon||k.Steps.Count!=1)return null;
                var step=k.Steps[0];
                if(step.HoldWhilePressed)return null;
                bool azom=step.Kind=="ab9"&&step.Value==Modes[i].Id;
                if(!azom&&(step.Kind!="keys"||step.Value!=Shortcut(i)))return null;
                if(direct.HasValue&&direct!=azom)return null;
                direct=azom;
            }
            return direct;
        }
        internal static void Switch(Sheet page,bool direct){
            if(!IsDirect(page).HasValue)throw new InvalidOperationException("Keep custom assignments. Edit individual gearbox buttons instead.");
            for(int i=0;i<Modes.Length;i++){
                var step=page.Keys[i].Steps[0];
                step.Kind=direct?"ab9":"keys";step.Value=direct?Modes[i].Id:Shortcut(i);
                if(!direct&&step.PressMs==0)step.PressMs=KeyTiming.Fast;
            }
        }
        static bool Online(IBackend host){
            var value=host.HubProperty(Connected);
            if(value==null)throw new InvalidOperationException("AZOM AB9 properties are unavailable. Enable a compatible AZOM plugin or restore the shortcuts.");
            return value is bool b?b:value.ToString()=="1"||string.Equals(value.ToString(),"true",StringComparison.OrdinalIgnoreCase);
        }
        static Mode Current(IBackend host){
            string label=host.HubProperty(LayoutName) as string;
            return Modes.FirstOrDefault(m=>m.Label==label);
        }
        internal static string Read(IBackend host){
            if(!Online(host))throw new InvalidOperationException("AZOM reports no AB9. Check the shifter connection.");
            var current=Current(host);
            if(current==null)throw new InvalidOperationException("AZOM did not report a recognized AB9 layout. Check its version.");
            return current.Label;
        }
        internal static string Select(IBackend host,string id,CancellationToken cancel,Action beforeDispatch){
            var mode=Find(id);
            if(mode==null)throw new FormatException("Choose a supported AB9 layout.");
            cancel.ThrowIfCancellationRequested();
            string previous=Read(host);
            beforeDispatch();
            host.HubAction(mode.Action);
            // TriggerAction has no return value and can ignore unknown actions.
            // Observe AZOM's selected profile. Neither retry nor emit a fallback
            // key here: the original request might already have taken effect.
            var watch=Stopwatch.StartNew();
            do{
                cancel.ThrowIfCancellationRequested();
                if(Current(host)==mode&&Online(host))
                    return previous==mode.Label?"AZOM already reported this layout":"AZOM profile matches";
            }while(watch.ElapsedMilliseconds<350&&!cancel.WaitHandle.WaitOne(25));
            cancel.ThrowIfCancellationRequested();
            throw new InvalidOperationException("AZOM did not confirm the requested layout. Check the AB9 profile before trying again.");
        }
    }
}
