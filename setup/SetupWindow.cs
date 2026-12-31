using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.ComponentModel;
using static Vovania.Deck.Ui;

namespace Vovania.Deck
{
    internal sealed class SetupWindow : Window
    {
        const string BuiltInLayout="Built-in Vovania";
        readonly string initial;
        readonly DockPanel root;
        readonly TextBlock subtitle=Text("Loading layout…",13,Muted,false,9);
        readonly TextBlock destination=Text("",13,Muted,false,8);
        readonly TextBlock hostVersion=Text("",13,Accent,false,7);
        readonly TextBlock source=Text("",15,Ui.Title,true,4);
        readonly TextBlock message=Text("",13,Warm,false,7);
        readonly TextBlock foot=Text("Settings are saved for the current Windows user.",13,Muted);
        readonly Button install;
        readonly Button getSimHub;
        readonly Board board;
        readonly WrapPanel tabs=new WrapPanel();
        readonly StackPanel detail=new StackPanel();
        readonly StackPanel problems=new StackPanel();
        readonly StackPanel repairs=new StackPanel();
        readonly List<KeyValuePair<string,string>> sources=new List<KeyValuePair<string,string>>();
        readonly InspectOnly check=new InspectOnly();
        readonly SetupDraft draft=new SetupDraft();
        Layout data=>draft.Data;
        Sheet page;
        string host="",origin="",profileSource,targetRevision,sourceRevision;
        SdkCheck compatibility=SdkCheck.Unknown;
        int selected;
        bool busy,finished;
        List<Problem> issues=new List<Problem>();
        internal SetupWindow(string initial){
            this.initial=initial;
            Title="D200H for SimHub Setup 1.2.7 · "+Files.Edition;
            FontFamily=Face;FontSize=14;Background=Ui.Base;Foreground=Ui.Title;
            WindowStartupLocation=WindowStartupLocation.CenterScreen;UseLayoutRounding=true;
            Width=Math.Min(1100,SystemParameters.WorkArea.Width-36);Height=Math.Min(874,SystemParameters.WorkArea.Height-42);
            MinWidth=Math.Min(850,Width);MinHeight=Math.Min(555,Height);
            Icon=Artwork.Decode(Files.Resource("Logo.png"),64);
            root=new DockPanel{LastChildFill=true,Margin=M(22,18,18,18)};
            var headline=Stack(Header("D200H for SimHub",Files.Edition+" edition  ·  Windows 11 x64"),Divider());
            DockPanel.SetDock(headline,Dock.Top);root.Children.Add(headline);
            install=Btn("Install plugin",()=>RunInstall(),true);
            install.IsEnabled=false;install.MinHeight=40;install.MinWidth=188;
            var cancel=Btn("Close",Close);cancel.MinHeight=40;
            var footer=Stack(Divider(),Pair(foot,Row(cancel,install)));
            DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);

            board=new Board(Select);board.Margin=M(0,0,0,12);
            var input=Pair(Stack(Section("01    LAYOUT"),source,subtitle),Dropdown("Choose layout",SourceChoices));
            var preview=Stack(input,tabs,Gap(4),board,detail);
            getSimHub=Btn("Get SimHub from simhubdash.com",()=>{
                using(var browser=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    "https://www.simhubdash.com/download-2/"){UseShellExecute=true,Verb="open"})){}
            });
            var target=Card(Stack(Section("02    SIMHUB FOLDER"),hostVersion,destination,
                Row(Btn("Find SimHub",()=>Host(Deployment.Find())),Btn("Browse for EXE",PickHost),getSimHub),Divider(),
                Text("Find D200H in the SimHub plugin list after restarting SimHub.",13,Muted)));
            var review=Card(Stack(Section("03    REVIEW"),message,problems,repairs,
                Text("Setup leaves the original Ulanzi files in place. Apps in the layout run only when triggered in SimHub.",12,Muted)));
            var right=Stack(target,review);
            var body=Pair(preview,right,357,20);
            body.Margin=M(0,4,8,2);
            body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            body.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var scroll=Scroll(body);
            scroll.SizeChanged+=(s,e)=>{
                if(!e.WidthChanged)return;
                bool wide=e.NewSize.Width>=760;
                body.ColumnDefinitions[1].Width=new GridLength(wide?20:0);
                body.ColumnDefinitions[2].Width=new GridLength(wide?Math.Min(357,e.NewSize.Width*.425):0);
                Grid.SetColumn(right,wide?2:0);Grid.SetRow(right,wide?0:1);
            };
            root.Children.Add(scroll);Content=root;
            Loaded+=(s,e)=>Run(this,Initialize);
            Closing+=(s,e)=>{
                if(busy||(!finished&&draft.HasChanges&&!Ask(this,"Close Setup and discard your unsaved app locations?")))e.Cancel=true;
            };
        }
        void Initialize(){
            Host(Deployment.Find());
            sources.AddRange(Studio.Profiles());
            if(initial!=null){
                try{LoadSource(initial,"Selected export");return;}
                catch(Exception e){Alert(this,"Could not read the selected file.\r\n"+ErrorText(e));}
            }
            string existing=Files.Profiles.Initial;
            if(existing!=null){
                try{LoadSource(existing,Files.Profiles.FromOld(existing)?"Import from AppData":"Current plugin layout");return;}
                catch(Exception ex){Alert(this,"Could not read previous settings. The original data was kept.\r\n"+ErrorText(ex));}
            }
            if(File.Exists(Files.Previous)){
                try{LoadSource(Files.Previous,"Previous plugin layout");return;}
                catch(Exception ex){Alert(this,"Could not read the backup layout.\r\n"+ErrorText(ex));}
            }
            // A clean public install starts with the path-free preset. Local
            // Studio exports remain available through an explicit selection.
            LoadSource(null,BuiltInLayout);
        }
        IEnumerable<KeyValuePair<string,Action>> SourceChoices(){
            yield return Choice("Ulanzi export or JSON…",()=>{
                string path=Pick(this,"Open layout",LayoutFilter);if(path!=null)LoadSource(path,"Selected file");
            });
            yield return Choice(".ulanziProfile folder…",()=>{
                string dir=PickFolder();if(dir!=null)LoadSource(dir,"From Ulanzi Studio");
            });
            foreach(var item in Studio.MenuLabels(sources))
                yield return Choice(item.Key,()=>LoadSource(item.Value,"Ulanzi Studio"));
            if(File.Exists(Files.Current))yield return Choice("Current plugin layout",()=>LoadSource(Files.Current,"From the plugin"));
            if(File.Exists(Files.Previous))yield return Choice("Previous plugin layout",()=>LoadSource(Files.Previous,"Previous copy"));
            if(!File.Exists(Files.Current)&&File.Exists(Files.Profiles.OldCurrent))
                yield return Choice("Import from AppData",()=>LoadSource(Files.Profiles.OldCurrent,"Import from AppData"));
            if(File.Exists(Files.Legacy))yield return Choice("From D200H Desk",()=>LoadSource(Files.Legacy,"D200H Desk"));
            yield return Choice(BuiltInLayout,()=>LoadSource(null,BuiltInLayout));
        }
        void LoadSource(string path,string label){
            var paths=Files.Profiles;
            var next=paths.ReadForSetup(path,out string managed,out string target,out string revision)
                ??(path==null?Layout.Preset():new Studio(Artwork.Prepare).Import(path));
            Artwork.Validate(next);
            if(!draft.Replace(next,()=>Ask(this,"Replace this layout and discard your unsaved app locations?")))return;
            profileSource=managed;targetRevision=target;sourceRevision=revision;
            origin=label;
            page=data.Find(data.Home);selected=Math.Max(0,Array.FindIndex(page.Keys,k=>k.Label=="Fire Up"));
            source.Text=(page.Profile==""?"D200H":page.Profile)+"  ·  "+label;
            source.ToolTip=path??"Choose your app locations before using the launch buttons.";
            subtitle.Text=Summary(data);
            Display();Check();
        }
        void Display(){
            tabs.Children.Clear();
            foreach(var p in data.Pages){
                tabs.Children.Add(Btn((p.Id==data.Home?"★ ":"")+Files.Clip(p.Name,24),()=>{
                    page=p;selected=0;Display();
                },p==page,p.Name));
            }
            board.Display(data,page,selected);Select(selected);
        }
        void Select(int slot){
            if(data==null||page==null)return;
            board.Select(slot);selected=slot;detail.Children.Clear();var k=page.Keys[slot];
            var stack=Stack(Text("Button "+(slot+1)+(String.IsNullOrEmpty(k.Label)?"":"   /   "+k.Label),16,Ui.Title,true,7));
            if(k.Steps.Count==0)stack.Children.Add(Text("No actions",13,Muted));
            for(int i=0;i<k.Steps.Count;i++){
                var op=k.Steps[i];
                string description=op.Title(data);
                var name=Text((i+1).ToString("00")+"    "+Files.Clip(description,105),13,op.Kind=="wait"?Dim:Ui.Title,false,5);
                name.ToolTip=op.NeedsLocation?op.ProgramName:op.Value;
                if(op.Kind=="app"&&!op.IsHub){
                    int j=i;
                    var fix=Btn(op.NeedsLocation?"Locate":"Replace",()=>Repair(page,slot,j));
                    fix.MinHeight=23;fix.Padding=M(7,1,7,1);fix.FontSize=12;
                    stack.Children.Add(Pair(name,fix));
                }else stack.Children.Add(name);
            }
            detail.Children.Add(Card(stack,12));
        }
        void PickHost(){
            var file=Pick(this,"Choose SimHubWPF.exe","SimHubWPF.exe|SimHubWPF.exe|Apps|*.exe");
            if(file!=null)Host(file);
        }
        void Host(string path){
            host="";compatibility=SdkCheck.Unknown;
            try{
                string dir=Deployment.VerifyHost(path);
                host=Path.Combine(dir,Deployment.HostFile);
                var version=Deployment.Version(host);
                compatibility=Deployment.Probe(dir);
                hostVersion.Text="SimHub  "+version+(compatibility.Message==""?"  ·  SDK methods found":"\r\n"+compatibility.Message);
                hostVersion.Foreground=compatibility.Message==""?Accent:Warm;
                destination.Text=Path.Combine(dir,Files.PluginFile);
                install.Content=File.Exists(destination.Text)?"Update plugin":"Install plugin";
            }catch(Exception e){
                host="";hostVersion.Text="Choose SimHubWPF.exe";hostVersion.Foreground=Warm;
                destination.Text=ErrorText(e);
            }
            getSimHub.Visibility=host==""||compatibility.Blocked?Visibility.Visible:Visibility.Collapsed;
            if(data!=null)Check();
        }
        void Repair(Sheet p,int i,int j){
            var step=p.Keys[i].Steps[j];
            if(step.Kind!="app"||step.IsHub)return;
            var path=Pick(this,"Find "+step.ProgramName,AppFilter,true);
            if(path==null)return;
            if(path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)&&!String.IsNullOrEmpty(step.Args)){
                Alert(this,"This action uses arguments. Choose the EXE file.");return;
            }
            draft.Locate(step,path);page=p;selected=i;Display();Check();
        }
        void Check(){
            install.IsEnabled=host!=""&&!compatibility.Blocked&&data!=null&&!busy;
            issues=Commands.Problems(data,check);problems.Children.Clear();repairs.Children.Clear();
            message.Foreground=issues.Count==0?Accent:Warm;
            message.Text=(issues.Count==0?"Paths and actions passed validation.":"Assignments to review · "+issues.Count)+
                (draft.HasChanges?"  ·  Unsaved app locations":"");
            foreach(var item in issues.Take(25)){
                var op=item.Step>=0?item.Page.Keys[item.Slot].Steps[item.Step]:null;
                var b=Btn("",()=>{
                    page=item.Page;selected=item.Slot;Display();
                    if(op!=null&&op.Kind=="app")Repair(page,item.Slot,item.Step);
                });
                b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                b.Content=Text(item.ToString(),13,Warm);problems.Children.Add(b);
            }
            if(issues.Count>0)repairs.Children.Add(Text("Select an issue to locate the file. Edit other assignments in the SimHub editor.",12,Muted,false,9));
            if(compatibility.Blocked)foot.Text="This SimHub installation cannot load the plugin.";
            else if(Deployment.RunningPath()!=null)foot.Text="Exit SimHub from the system tray before installing.";
            else if(host!="")foot.Text="Settings and icons   ·   "+Files.Current;
            else foot.Text="Install SimHub first, then select SimHubWPF.exe.";
        }
        async void RunInstall(){
            if(busy||data==null||finished)return;
            try{
                Check();compatibility.Require();Deployment.RequireClosed();
                string directory=Deployment.VerifyHost(host,resolveLinks:false);
                Artwork.Validate(data);
                string plugin=Path.Combine(directory,Files.PluginFile);
                bool updating=File.Exists(plugin);
                string info="Layout   ·   "+origin+"\r\nPlugin   ·   "+plugin+
                    "\r\nLayout and icons   ·   "+Files.Current;
                if(Files.Profiles.FromOld(profileSource))info+="\r\nSetup keeps the original AppData folder.";
                if(compatibility.Message!="")info+="\r\n"+compatibility.Message;
                if(File.Exists(Files.Current))info+="\r\nSetup backs up the current layout before replacing it with changes.";
                if(issues.Count>0)info+="\r\n\r\n"+string.Join("\r\n",issues.Select(x=>x.ToString()))+
                    "\r\nA required step with an error blocks that button. Missing optional apps are skipped.";
                string action=updating?"Update":"Install";
                if(!Review.Confirm(this,action+" D200H in SimHub?",ReviewText.Describe(data),info,action))return;
                busy=true;root.IsEnabled=false;foot.Text="Copying the plugin and checking the saved files…";
                await Task.Run(()=>Deployment.Install(data,directory,profileSource,targetRevision,sourceRevision));
                finished=true;Success(directory,updating);
            }catch(PartialInstallException ex){
                foot.Text="Plugin installed. Review the layout files before starting SimHub.";
                Alert(this,ex.Message);
            }catch(Exception ex){
                foot.Text="Setup did not finish. Resolve the issue and try again.";
                Alert(this,ex.Message);
            }finally{busy=false;root.IsEnabled=true;}
        }
        void Success(string dir,bool updating){
            var card=Stack(Header(updating?"Plugin updated":"Plugin installed","D200H   /   "+Summary(data)),Divider(),
                Text("1    Release the panel",16,Ui.Title,true,6),
                Text("Exit Ulanzi Studio and D200H Desk from the system tray. If you use OpenDeck, release the D200H in OpenDeck.",14,Muted,false,15),
                Text("2    Enable D200H in SimHub",16,Ui.Title,true,6),
                Text("Open SimHub and enable D200H. If you see no prompt, open Settings → Plugins. Restart SimHub when prompted.",14,Muted,false,15),
                Text("3    Check the icons and button assignments",16,Ui.Title,true,6),
                Text("Open D200H in SimHub and select Test buttons. When you finish testing, select Enable actions.",14,Muted,false,15));
            if(issues.Count>0)card.Children.Add(Text("Assignments to review · "+issues.Count+". Select Check layout in the plugin.",14,Warm,true,12));
            card.Children.Add(Divider());
            card.Children.Add(Text(Path.Combine(dir,Files.PluginFile)+"\r\n"+Files.Current,13,Dim,false,16));
            card.Children.Add(Row(Btn("Done",Close,true)));
            var panel=Card(card,24);panel.MaxWidth=710;panel.Margin=new Thickness(25);panel.VerticalAlignment=VerticalAlignment.Center;
            Content=Scroll(panel);
        }
        sealed class InspectOnly : IActions
        {
            public void CheckFile(string file){
                if(!File.Exists(file))throw new FileNotFoundException("Could not find "+Op.FileName(file)+". Choose the file.");
            }
            public IntPtr Foreground(){throw new NotSupportedException();}
            public void Send(List<Stroke> keys,int milliseconds,IntPtr foreground,string onlyIn,System.Threading.CancellationToken cancel,Action beforeDown,KeyDelivery delivery,KeyboardHold hold){throw new NotSupportedException();}
            public void Open(string exe,string args,Action beforeStart){throw new NotSupportedException();}
            public void Link(string url,Action beforeStart){throw new NotSupportedException();}
            public void HubAction(string name){throw new NotSupportedException();}
            public void HubInput(string name){throw new NotSupportedException();}
        }
    }
}
