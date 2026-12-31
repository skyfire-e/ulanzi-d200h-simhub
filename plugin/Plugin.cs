using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SimHub.Plugins;
using System.Runtime.InteropServices;
using Vovania.Deck;

[assembly: AssemblyTitle("D200H for SimHub")]
[assembly: AssemblyProduct("D200H for SimHub · "+Files.Edition)]
[assembly: AssemblyVersion("1.2.6.0")]
[assembly: AssemblyFileVersion("1.2.6.0")]
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Vovania
{
    [PluginName("D200H")]
    [PluginDescription("Ulanzi D200H · layouts, buttons and macros over USB")]
    [PluginAuthor("Vovania")]
    public sealed class D200HPlugin : IInputPlugin, IWPFSettingsV2
    {
        public PluginManager PluginManager {get;set;}
        public string LeftMenuTitle=>"D200H";
        public ImageSource PictureIcon{
            get{try{return Artwork.Decode(Files.Resource("Logo.png"),64);}catch{return null;}}
        }
        volatile Engine engine;
        public void Init(PluginManager pluginManager)
        {
            PluginManager=pluginManager;
            engine?.Dispose();
            string error="";
            Layout profile=null;
            string revision=null;
            try{
                if(File.Exists(Files.Current)){
                    if(!Files.IsFile(Files.Current,true))throw new InvalidDataException("Choose a readable layout file.");
                    profile=Layout.LoadChecked(Files.Current,Artwork.Validate,out revision);
                }
            }catch(Exception e){error="Actions disabled. Open D200H.previous.json or import a profile. "+e.Message;}
            var platform=new HubBackend(pluginManager);
            var controller=new Engine(platform,profile,revision);
            engine=controller;
            try{
                this.AttachDelegate("Connected",()=>controller.Connected);
                this.AttachDelegate("Ready",()=>controller.Ready);
                this.AttachDelegate("Page",()=>controller.PageName);
                this.AttachDelegate("LastButton",()=>controller.LastKey);
                this.AttachDelegate("TestMode",()=>controller.Snapshot().Test);
                this.AttachDelegate("PressCount",()=>controller.Counter(s=>s.Presses));
                this.AttachDelegate("ShortcutCount",()=>controller.Counter(s=>s.Pulses));
                this.AttachDelegate("AcceptedShortcuts",()=>controller.Counter(s=>s.AcceptedShortcuts));
                this.AttachDelegate("InterruptedShortcuts",()=>controller.Counter(s=>s.InterruptedShortcuts));
                this.AttachDelegate("PartialShortcuts",()=>controller.Counter(s=>s.PartialShortcuts));
                this.AttachDelegate("RejectedShortcuts",()=>controller.Counter(s=>s.RejectedShortcuts));
                this.AttachDelegate("FailedKeyReleases",()=>controller.Counter(s=>s.FailedKeyReleases));
                this.AttachDelegate("CancelledBeforeKeys",()=>controller.Counter(s=>s.CancelledBeforeKeys));
                this.AttachDelegate("CancelledAfterKeys",()=>controller.Counter(s=>s.CancelledAfterKeys));
                this.AttachDelegate("SkippedCount",()=>controller.Counter(s=>s.Skipped));
                this.AttachDelegate("ErrorCount",()=>controller.Counter(s=>s.Failed));
                this.AttachDelegate("InputGaps",()=>controller.Counter(s=>s.InputGaps));
                this.AttachDelegate("PendingInputReleases",()=>controller.Snapshot().PendingReleases);
                this.AttachDelegate("FailedInputReleases",()=>controller.Counter(s=>s.UnreleasedInputs));
                this.AttachDelegate("SlowInputCalls",()=>controller.Snapshot().SlowInputs);
                this.AttachDelegate("KeyboardReleasePending",()=>controller.Snapshot().PendingKeys!="");
                this.AttachDelegate("Pending",()=>controller.Counter(s=>s.Pending));
                this.AttachDelegate("LastResult",()=>controller.Snapshot().Result);
                this.AttachDelegate("AB9Requests",()=>controller.Counter(s=>s.Ab9Requests));
                this.AttachDelegate("AB9ProfileMatches",()=>controller.Counter(s=>s.Ab9Matches));
                this.AttachDelegate("WideDisplay",()=>controller.Pressed(Wire.WideSlot));
                for(int i=0;i<13;i++){
                    int slot=i;
                    this.AttachDelegate(Commands.RawName(i),()=>controller.Pressed(slot));
                }
                this.AddAction("Home",(pm,name)=>controller.Shift(0));
                this.AddAction("NextPage",(pm,name)=>controller.Shift(1));
                this.AddAction("PreviousPage",(pm,name)=>controller.Shift(-1));
                this.AddAction("Back",(pm,name)=>controller.Back());
                this.AddAction("PauseActions",(pm,name)=>controller.TestMode(true));
                this.AddAction("EnableActions",(pm,name)=>controller.TestMode(false));
            }catch(Exception e){error="Could not register SimHub properties · "+e.Message;}
            if(error!="")controller.Error(error);
            controller.Start();
        }
        public void End(PluginManager pluginManager)
        {
            var old=engine;engine=null;old?.Dispose();
        }
        internal static string HubPath=>Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"SimHubWPF.exe");
        public Control GetWPFSettingsControl(PluginManager pluginManager)
        {
            try{
                var active=engine;
                if(active==null)return new UserControl{Content=new TextBlock{Text="Enable the D200H plugin and restart SimHub."}};
                return new Editor(active,HubPath);
            }catch(Exception e){
                return new UserControl{Content=new TextBox{Text="Could not open the D200H editor.\r\n"+e.GetBaseException().Message,IsReadOnly=true,TextWrapping=TextWrapping.Wrap}};
            }
        }
        sealed class HubBackend : WindowsActions,IBackend,IInputRegistry
        {
            readonly PluginManager manager;
            readonly MiniStats stats=new MiniStats();
            readonly HashSet<string> inputs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal HubBackend(PluginManager pm){manager=pm;}
            public IPanel Connect()=>WindowsPanel.Connect();
            public void CheckAvailable()=>WindowsPanel.CheckConflict();
            public LoadData? Sample(bool active)=>stats.Sample(active);
            public byte[] Reduce(byte[] data,int level)=>Artwork.Reduce(data,level);
            public override void HubAction(string name)=>manager.TriggerAction(name);
            public object HubProperty(string name)=>manager.GetPropertyValue(name);
            public void Register(string input)
            {
                lock(inputs){
                    if(inputs.Contains(input))return;
                    manager.AddInput(input,typeof(D200HPlugin));inputs.Add(input);
                }
            }
            public override void HubInput(string name){
                manager.TriggerInput(name,typeof(D200HPlugin),PressType.Default);
            }
            public void InputState(string input,bool down){
                if(down)manager.TriggerInputPress(input,typeof(D200HPlugin));
                else manager.TriggerInputRelease(input,typeof(D200HPlugin));
            }
        }
    }
}
