using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using static Vovania.Deck.Ui;

namespace Vovania.Deck
{
    internal sealed partial class Editor : UserControl
    {
        readonly Engine engine;
        readonly string hubExe;
        readonly Board board;
        readonly StackPanel pages=new StackPanel();
        readonly StackPanel inspect=new StackPanel();
        readonly StackPanel options=new StackPanel();
        readonly StackPanel warnings=new StackPanel();
        readonly TextBlock connection=Text("",14,Title,true);
        readonly TextBlock status=Text("",13,Muted);
        readonly TextBlock errors=Text("",13,Bad);
        TextBlock summary;
        readonly TextBlock editStatus=Text("",13,Accent);
        TextBlock metrics;
        readonly Button save,test;
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};
        readonly WindowsActions checks=new WindowsActions();
        readonly Grid columns=new Grid();
        readonly Border inspector;
        readonly StackPanel left;
        Layout doc;
        Sheet selected;
        KeyDef copied;
        int slot=0,step=0,pressCount;
        DateTime flashEnd;
        bool dirty,imported;
        string digest,backupRevision;
        bool externalEdit,diskMissing;
        void SetDiskState(string disk){
            externalEdit=digest!=disk;
            diskMissing=disk=="missing";
        }
        KeyDef Current=>selected.Keys[slot];
        internal Editor(Engine engine,string hubPath)
        {
            this.engine=engine;hubExe=hubPath;
            FontFamily=Face;FontSize=14;Background=Ui.Base;Foreground=Title;
            UseLayoutRounding=true;
            var live=engine.Snapshot();
            doc=live.Screen?.Document.Copy()??Layout.Preset();
            selected=doc.Find(live.Screen?.Page.Id)??doc.Find(doc.Home);
            slot=Math.Max(0,Array.FindIndex(selected.Keys,k=>k.Label=="Fire Up"));
            imported=dirty=live.Screen==null;
            pressCount=live.Presses;
            CompareRevision(live.Screen);
            board=new Board(PickKey,Swap);
            test=Btn("Test buttons",()=>{engine.TestMode(!engine.Snapshot().Test);UpdateStatus();});
            save=Btn("Save",()=>SaveCurrent(),true);
            var menu=Dropdown("Profile",ProfileMenu);
            var shell=new DockPanel{LastChildFill=true};
            var header=Stack(Pair(Header("D200H","ULANZI   /   SIMHUB   ·   "+Files.Edition),Row(menu,test,save)),
                Gap(6),connection,status,errors,editStatus);
            header.Margin=M(18,16,12,10);
            DockPanel.SetDock(header,Dock.Top);shell.Children.Add(header);
            left=Stack(pages,board,Gap(14),options,warnings);
            inspector=Card(inspect);inspector.VerticalAlignment=VerticalAlignment.Top;
            columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            columns.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            columns.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            columns.Children.Add(left);columns.Children.Add(inspector);ArrangeEditor(920);
            var content=Scroll(columns);
            content.Margin=M(18,0,12,14);
            content.SizeChanged+=(s,e)=>{if(e.WidthChanged)ArrangeEditor(e.NewSize.Width);};
            shell.Children.Add(content);Content=shell;
            Refresh("Choose a saved page to show it on the D200H.");
            timer.Tick+=(s,e)=>UpdateStatus();
            Loaded+=(s,e)=>{
                bool warned=externalEdit,missing=diskMissing;
                SetDiskState(CurrentHash());
                if(warned!=externalEdit||missing!=diskMissing)Flag();
                UpdateStatus();timer.Start();
            };
            Unloaded+=(s,e)=>timer.Stop();
            UpdateStatus();
        }
        void ArrangeEditor(double width)
        {
            bool split=width>=775;
            columns.ColumnDefinitions[1].Width=new GridLength(split?Math.Max(370,Math.Min(450,width*.43)):0);
            Grid.SetRow(inspector,split?0:1);Grid.SetColumn(inspector,split?1:0);
            inspector.Margin=M(split?15:0,split?0:12,0,10);
            left.MaxWidth=split?780:600;
        }
        static string CurrentHash(){
            try{return ProfilePaths.Revision(Files.Current);}
            catch{return null;}
        }
        void CompareRevision(Request current){
            string disk=CurrentHash();
            digest=current?.Revision??(current==null?"missing":disk);
            SetDiskState(disk);
        }
        void UpdateStatus(){
            var state=engine.Snapshot();
            var shown=state.Screen?.Page;
            string lead=state.Ready?(state.Test?"Test mode":"Connected"):(state.Connected?"Syncing":"Disconnected");
            connection.Text=lead+(shown==null?"":"   /   "+(state.Ready?"Panel · ":"Target · ")+shown.Name)+
                (shown?.Id==selected.Id?"":"   /   Editing · "+selected.Name);
            connection.Foreground=state.Ready?(state.Test?Live:Accent):Warm;
            status.Text=state.Test?"Actions paused. "+state.TestProgress+
                (state.UsbDown==0?"":"   ·   Release "+state.HeldButtons)+"   /   "+(state.Ready?state.Last:state.Link):
                state.Link+(state.Last!=""&&state.Ready?"   /   "+state.Last:"")+
                    (state.Result!=""&&state.Result!=state.KeyNotice&&state.Ready?"   /   "+state.Result:"");
            string pending=state.UnreleasedInputs==0?"":"SimHub inputs awaiting release · "+state.UnreleasedInputs+
                ". Open Diagnostics and choose Retry releases. ";
            if(state.SlowInputs>0)pending+="SimHub press or release calls over 500 ms · "+state.SlowInputs+
                ". Waiting for release · "+state.PendingReleases+". ";
            if(state.PendingKeys!="")pending+="Press and release these keys on the keyboard before trying again: "+state.PendingKeys+". ";
            errors.Text=string.Join(" ",new[]{pending.Trim(),state.KeyNotice,state.Fault}.Where(x=>x!=""));
            errors.Visibility=errors.Text==""?Visibility.Collapsed:Visibility.Visible;
            test.Content=state.Test?"Enable actions":"Test buttons";Selected(test,state.Test);
            metrics.Text="Presses "+state.Presses+"   ·   Shortcuts "+state.Pulses+"   ·   Queued / running "+state.Pending+
                "   ·   Skipped "+state.Skipped+"   ·   Errors "+state.Failed;
            if(state.Presses!=pressCount){
                pressCount=state.Presses;
                // A hardware event can highlight but never retarget an edit,
                // even while a modal confirmation is pumping WPF messages.
                if(state.LastPressPage==selected.Id&&state.LastKey>0){
                    board.Flash(state.LastKey-1);flashEnd=DateTime.UtcNow.AddMilliseconds(450);
                }
            }
            if(DateTime.UtcNow>flashEnd)board.Flash(-1);
            board.Clock();
        }
        void Refresh(string note=""){
            DrawPages();board.Display(doc,selected,slot);DrawOptions();DrawKey();Report();Flag(note);
        }
        void Flag(string note=""){
            save.Content=dirty?"Save and show":"Save";
            save.IsEnabled=dirty;
            editStatus.Foreground=dirty||externalEdit?Warm:Muted;
            editStatus.Text=(!externalEdit?"":diskMissing?"The saved file is missing. Saving creates a new copy. ":
                "The file on disk differs from the loaded layout. Choose Profile → Reload from disk to review it. ")+
                (dirty?"Changes are unsaved. ":"")+note;
            editStatus.Visibility=editStatus.Text==""?Visibility.Collapsed:Visibility.Visible;
            summary.Text=Summary(doc);
        }
        void Change(){dirty=true;Flag();}
        void SelectPage(Sheet p){
            if(p==null)return;
            selected=p;slot=step=0;Refresh();
        }
        void DrawPages(){
            pages.Children.Clear();
            summary=Text(Summary(doc),13,Muted);
            var tabs=new WrapPanel();
            foreach(var p in doc.Pages){
                string title=(doc.Home==p.Id?"★  ":"")+Files.Clip(p.Name,25);
                tabs.Children.Add(Btn(title,()=>{
                    SelectPage(p);
                    if(dirty)Flag("Editing only. Save and show to update the D200H.");
                    else if(engine.Snapshot().Screen?.Page.Id!=p.Id)engine.ShowPage(p.Id);
                    UpdateStatus();
                },p==selected,p.Name));
            }
            tabs.Children.Add(Dropdown("Pages",PageMenu));
            var show=Btn("Show on panel",()=>{
                if(dirty){if(Ask(this,"Save changes and show the selected page on the D200H?"))SaveCurrent();}
                else {engine.ShowPage(selected.Id);Flag("Sending page ‘"+selected.Name+"’.");}
            },false,"Send or resend this page to the panel");
            pages.Children.Add(Pair(Stack(Text(string.IsNullOrEmpty(selected.Profile)?"My layout":selected.Profile,22,Title,true),summary),show));
            pages.Children.Add(Gap(12));pages.Children.Add(tabs);pages.Children.Add(Gap(4));
        }
        void DrawOptions(){
            options.Children.Clear();
            GearboxOptions();
            metrics=Text("",12,Dim);
            var bright=Text("Brightness   "+doc.Brightness+" %",13,Title,true);
            var slider=new Slider{Minimum=1,Maximum=100,Value=doc.Brightness,TickFrequency=1,IsSnapToTickEnabled=true,
                Foreground=Accent,Margin=M(0,7,0,8),MinWidth=90,Style=new Style(typeof(Slider))};
            slider.ValueChanged+=(s,e)=>{doc.Brightness=(int)Math.Round(e.NewValue);bright.Text="Brightness   "+doc.Brightness+" %";Change();};
            var mode=Dropdown(selected.Mini=="clock"?"Clock":"CPU · RAM · GPU",()=>new[]{
                Choice("Clock",()=>Mini("clock")),Choice("PC stats",()=>Mini("stats"))});
            var wide=Dropdown(Files.Clip(doc.Find(selected.WidePage)?.Name??"No action",26),WideOptions);
            var program=Dropdown(Files.Clip(string.IsNullOrEmpty(selected.OnlyIn)?"Any active app":selected.OnlyIn,28),AppOptions);
            var linked=Dropdown(Files.Clip(string.IsNullOrEmpty(selected.ActivateFor)?"Manual only":selected.ActivateFor,28),LinkOptions);
            var raw=Toggle("Send all 13 button inputs to SimHub",doc.PublishInputs,b=>{doc.PublishInputs=b;Change();});
            var info=Text("Inputs Button01–Button13 run alongside button actions. Add a SimHub input step for a separate binding.",12,Muted);
            options.Children.Add(Card(Stack(Pair(Stack(bright,slider),Stack(Section("Wide display"),mode)),
                Row(Stack(Section("Press wide display"),wide),Stack(Section("Send shortcuts to"),program)),
                Row(Stack(Section("Open page when this app becomes active"),linked)),
                Text("Page settings apply to this page only. App links switch pages when the panel is idle.",12,Muted),
                Divider(),raw,info,Gap(11),metrics),13));
            options.Children.Add(Row(Btn("Check layout",()=>{Report(true);engine.Clear();}),Btn("Discard changes",Revert),Btn("Diagnostics",Diagnostics)));
            options.Children.Add(Text("Select a button to edit it. Drag one button onto another to swap them.",12,Muted,false,10));
        }
        void GearboxOptions(){
            bool? direct=Gearbox.IsDirect(selected);
            if(!direct.HasValue&&!selected.Keys.Any(k=>k.Steps.Any(op=>op.Kind=="ab9")))return;
            var label=Text(direct==true?"Direct AZOM actions":direct==false?"Keyboard shortcuts · Shift+F1–F10":"Custom gearbox bindings",15,Title,true,6);
            var note=Text("Check the AB9 connection and current AZOM profile without changing the layout.",12,Muted,false,6);
            var controls=Row(Btn("Check AZOM",()=>{
                try{note.Text="AZOM reports · "+engine.ReadGearbox();note.Foreground=Accent;}
                catch(Exception e){note.Text=Files.Clip(e.Message,200);note.Foreground=Warm;}
            }));
            if(direct.HasValue)controls.Children.Add(Btn(direct.Value?"Restore shortcuts":"Use AZOM actions",()=>{
                if(!direct.Value){
                    string current=engine.ReadGearbox();
                    if(!Ask(this,"AZOM reports ‘"+current+"’. Replace the ten Shift+F shortcuts with direct AB9 actions?"+
                        "\r\n\r\nThese actions change the active AZOM profile even if the game is in the background. Each button sends one action. No fallback shortcut is sent."+
                        (doc.PublishInputs?"\r\n\r\nAll 13 button inputs are also enabled. Check for duplicate SimHub bindings.":"")))return;
                }
                Gearbox.Switch(selected,!direct.Value);Change();
                Refresh("Review the ten gearbox buttons and save to apply the change.");
            }));
            options.Children.Add(Card(Stack(Section("MOZA AB9"),label,note,controls),13));
            options.Children.Add(Gap(10));
        }
        IEnumerable<KeyValuePair<string,Action>> WideOptions(){
            yield return Choice("No action",()=>{selected.WidePage="";Change();board.Clock();DrawOptions();});
            foreach(var p in doc.Pages.Where(x=>x!=selected))
                yield return Choice("Go to "+p.Name,()=>{selected.WidePage=p.Id;Change();board.Clock();DrawOptions();});
        }
        void ShortcutTarget(string exe){
            selected.OnlyIn=exe;Change();DrawOptions();DrawKey();Report();
        }
        IEnumerable<KeyValuePair<string,Action>> AppOptions(){
            yield return Choice("Any active app",()=>ShortcutTarget(null));
            yield return Choice("Choose EXE…",()=>{
                var exe=Pick(this,"Allow keyboard shortcuts only in this app","Windows app|*.exe");
                if(exe==null)return;
                var name=Path.GetFileName(exe);
                if(!Commands.ValidProgramName(name)){Alert(this,"Choose a Windows EXE file.");return;}
                ShortcutTarget(name);
            });
        }
        IEnumerable<KeyValuePair<string,Action>> LinkOptions(){
            yield return Choice("Manual only",()=>{selected.ActivateFor=null;Change();DrawOptions();});
            yield return Choice("Link to EXE…",()=>{
                var exe=Pick(this,"Open this page when an app becomes active","Windows app|*.exe");
                if(exe==null)return;
                var name=Path.GetFileName(exe);
                if(!Commands.ValidProgramName(name)){Alert(this,"Choose a Windows EXE file.");return;}
                var other=doc.Pages.FirstOrDefault(p=>p!=selected&&string.Equals(p.ActivateFor,name,StringComparison.OrdinalIgnoreCase));
                if(other!=null){
                    if(!Ask(this,"Move the app link from ‘"+other.Name+"’ to ‘"+selected.Name+"’?"))return;
                    other.ActivateFor=null;
                }
                selected.ActivateFor=name;Change();DrawOptions();
            });
        }
        void Mini(string mode){
            selected.Mini=mode;Change();board.Clock();DrawOptions();
        }
        void Diagnostics(){
            var s=engine.Snapshot();
            string version="—";
            try{version=FileVersionInfo.GetVersionInfo(hubExe).FileVersion??version;}catch{}
            string Ago(DateTime time)=>time==default(DateTime)?"none":Math.Max(0,(int)(DateTime.UtcNow-time).TotalSeconds)+" s ago";
            string result="D200H  "+Files.Edition+"  "+typeof(Editor).Assembly.GetName().Version+"   /   SimHub  "+version+"\r\n"+
                "Process  "+(IntPtr.Size*8)+" bit   /   USB  "+(s.Connected?"connected":"disconnected")+"\r\n"+
                "Button actions  "+(s.Test?"paused":s.Ready?"enabled":"waiting")+"   /   Button test  "+(s.Test?"yes":"no")+"\r\n"+
                "Input reports  "+s.Reports+"   /   Last  "+Ago(s.LastReport)+"\r\n"+
                "USB input gaps  "+s.InputGaps+"   /   Slow SimHub press or release calls  "+s.SlowInputs+"\r\n"+
                "SimHub releases pending  "+s.PendingReleases+"   /   Failed releases  "+s.UnreleasedInputs+
                "   /   Keyboard release pending  "+(s.PendingKeys==""?"no":"yes")+"\r\n"+
                "0303 info  "+s.Info+"   /   0103 heartbeats  "+s.Beats+"   /   Other or invalid  "+s.Invalid+"\r\n"+
                "Transfers  "+s.Sent+"   /   010B replies  "+s.Received+"   /   Presses  "+s.Presses+"\r\n"+
                "USB releases  "+s.UsbReleases+"   /   Still down  "+s.HeldButtons+"\r\n"+
                "Button test  "+s.TestProgress+"\r\n"+
                "Last button  "+(s.LastKey==0?"none":s.LastKey.ToString())+"   /   "+Ago(s.LastPress)+"   /   Repeated edges  "+s.Duplicates+"\r\n"+
                "Last key frame  "+(s.LastFrame==""?"none":s.LastFrame)+"   /   Invalid key reports  "+s.InvalidKeys+"\r\n"+
                "Shortcuts accepted by Windows  "+s.AcceptedShortcuts+"   /   Completed taps  "+s.Pulses+
                "   /   Interrupted  "+s.InterruptedShortcuts+"\r\n"+
                "Partial key presses  "+s.PartialShortcuts+"   /   Rejected shortcuts  "+s.RejectedShortcuts+
                "   /   Failed key releases  "+s.FailedKeyReleases+"\r\n"+
                "Jobs cancelled before keyboard input  "+s.CancelledBeforeKeys+"   /   After input  "+s.CancelledAfterKeys+"\r\n"+
                (s.KeyNotice==""?"":s.KeyNotice+"\r\n")+
                "SimHub presses  "+s.InputDown+"   /   Releases  "+s.InputUp+"\r\n"+
                "Actions finished  "+s.Completed+"   /   Page changes  "+s.Navigations+"   /   Active or queued  "+s.Pending+"\r\n"+
                "Optional apps skipped  "+s.Omitted+"\r\n"+
                "AB9 layout requests  "+s.Ab9Requests+"   /   AZOM profile matches  "+s.Ab9Matches+"\r\n"+
                "Skipped  "+s.Skipped+"   /   Cancelled  "+s.Cancelled+"   /   Errors  "+s.Failed+"\r\n"+
                "Last result  "+(s.Result==""?"none":s.Result)+"\r\n"+
                "Last packet  "+s.Bytes+" bytes   /   Pages  "+(s.Screen?.Document.Pages.Count??0)+"\r\n"+
                "Layout loaded  "+(s.Screen!=null?"yes":"no")+"   /   Action error  "+(s.Fault!=""?"yes":"no");
            var dialog=Dialog(this,"D200H diagnostics",625,Math.Min(620,SystemParameters.WorkArea.Height*.88));
            var content=new DockPanel{LastChildFill=true,Margin=new Thickness(18)};
            var explanation=Stack(Text("Connection diagnostics",20,Title,true,8),
                Text("Session totals exclude file names, paths, assignments and device identity. A sent command does not confirm the game received it.",13,Muted,false,14));
            DockPanel.SetDock(explanation,Dock.Top);content.Children.Add(explanation);
            var commands=Row(Btn("Copy summary",()=>{Clipboard.SetText(result);dialog.Close();},true),Btn("Close",dialog.Close));
            if(s.UnreleasedInputs>0)commands.Children.Add(Btn("Retry releases",()=>{
                engine.RetryReleases();dialog.Close();
            }));
            DockPanel.SetDock(commands,Dock.Bottom);content.Children.Add(commands);
            content.Children.Add(Review.Viewer(result));
            dialog.Content=content;dialog.ShowDialog();
        }
        IEnumerable<KeyValuePair<string,Action>> PageMenu(){
            yield return Choice("New page",()=>NewPage(false));
            yield return Choice("Duplicate page",()=>NewPage(true));
            yield return Choice("Rename page",()=>{
                var name=Prompt(this,"Page name",selected.Name);if(name==null)return;
                selected.Name=name;Change();Refresh();
            });
            yield return Choice("Set as home",()=>{doc.Home=selected.Id;Change();Refresh();});
            yield return Choice("Move left",()=>ReorderPage(-1));
            yield return Choice("Move right",()=>ReorderPage(1));
            yield return Choice("Delete page",RemovePage);
        }
        void ReorderPage(int amount){
            int pos=doc.Pages.IndexOf(selected),next=pos+amount;
            if(next<0||next>=doc.Pages.Count)return;
            doc.Pages.RemoveAt(pos);doc.Pages.Insert(next,selected);Change();Refresh();
        }
        void NewPage(bool clone){
            if(doc.Pages.Count>=120){Alert(this,"The layout already has 120 pages.");return;}
            string name=Prompt(this,"Page name",clone?selected.Name+" · copy":"Page "+(doc.Pages.Count+1));
            if(name==null)return;
            var target=clone?selected.Duplicate(name):new Sheet{Name=name,Profile=selected.Profile};
            doc.Pages.Add(target);Change();SelectPage(target);
        }
        void RemovePage(){
            if(doc.Pages.Count<=1){Alert(this,"Keep at least one page.");return;}
            var links=doc.Pages.Where(p=>p!=selected).SelectMany(p=>p.Keys)
                .SelectMany(k=>k.Steps).Where(x=>(x.Kind=="page"||x.Kind=="once")&&x.Value==selected.Id).ToList();
            var wideLinks=doc.Pages.Where(p=>p!=selected&&p.WidePage==selected.Id).ToList();
            var start=doc.Home==selected.Id?doc.Pages.First(p=>p!=selected):doc.Find(doc.Home);
            string note=links.Count==0?"":"\r\nLinks to this page ("+links.Count+") will open ‘"+start.Name+"’.";
            if(wideLinks.Count>0)note+="\r\nWide display links to this page ("+wideLinks.Count+") will be cleared.";
            if(!Ask(this,"Delete page ‘"+selected.Name+"’ from the layout?"+note))return;
            foreach(var op in links)op.Value=start.Id;
            foreach(var p in wideLinks)p.WidePage="";
            doc.Pages.Remove(selected);doc.Home=start.Id;Change();SelectPage(start);
        }
        void PickKey(int n){
            if(n<0||n>12)return;
            slot=n;step=0;board.Select(slot);DrawKey();
        }
        void Swap(int source,int target){
            if(source==target)return;
            var k=selected.Keys[target];selected.Keys[target]=selected.Keys[source];selected.Keys[source]=k;
            slot=target;step=0;Change();Refresh();
        }
        void Report(bool showAll=false){
            warnings.Children.Clear();
            var issues=Commands.Problems(doc,checks);
            if(issues.Count==0){
                if(showAll){Artwork.Validate(doc);warnings.Children.Add(Text("All actions and icons passed validation.",13,Accent));}
                return;
            }
            warnings.Children.Add(Text("Assignments to review · "+issues.Count,14,Warm,true,7));
            foreach(var issue in issues.Take(showAll?120:5)){
                var button=Btn("",()=>{
                    SelectPage(issue.Page);slot=issue.Slot;step=Math.Max(0,issue.Step);
                    board.Select(slot);DrawKey();inspect.BringIntoView();
                });
                button.Content=Text(issue.ToString(),13,Warm);button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                warnings.Children.Add(button);
            }
        }
        IEnumerable<KeyValuePair<string,Action>> ProfileMenu(){
            yield return Choice("Import file…",()=>{
                string path=Pick(this,"Open layout",LayoutFilter);if(path!=null)Import(path);
            });
            yield return Choice("Ulanzi Studio folder…",()=>{var path=PickFolder();if(path!=null)Import(path);});
            foreach(var item in Studio.MenuLabels(Studio.Profiles()))
                yield return Choice(item.Key,()=>Import(item.Value));
            if(File.Exists(Files.Profiles.OldCurrent))yield return Choice("Import from legacy AppData folder",()=>Import(Files.Profiles.OldCurrent));
            if(File.Exists(Files.Legacy))yield return Choice("Import from D200H Desk",()=>Import(Files.Legacy));
            if(File.Exists(Files.Current))yield return Choice("Reload from disk",()=>Import(Files.Current));
            if(File.Exists(Files.Previous))yield return Choice("Restore previous copy",()=>Import(Files.Previous));
            yield return Choice("Built-in Vovania layout",()=>Import(null));
            yield return Choice("Export JSON…",Export);
            yield return Choice("Show layout folder",()=>{
                string dir=Path.GetDirectoryName(Files.Current);
                if(!Directory.Exists(dir)){Alert(this,"Save the layout to create its folder.");return;}
                using(var p=Process.Start(new ProcessStartInfo(dir){UseShellExecute=true,Verb="open"})){}
            });
        }
        void Import(string path){
            if(dirty&&!Ask(this,"Replace unsaved changes with a different layout?"))return;
            Layout incoming=null;
            string source=null,target=null,stamp=null;
            if(path!=null&&File.Exists(path))incoming=Files.Profiles.ReadForSetup(path,out source,out target,out stamp);
            if(incoming==null)incoming=path==null?Layout.Preset():new Studio(Artwork.Prepare).Import(path);
            Artwork.Validate(incoming);
            backupRevision=source==Files.Previous?stamp:null;
            if(Files.Profiles.IsCurrent(source)){digest=target;externalEdit=false;}
            doc=incoming;selected=doc.Find(doc.Home);slot=step=0;imported=dirty=true;
            Refresh("Save the imported layout to show it on the panel.");
        }
        void Export(){
            var dialog=new SaveFileDialog{FileName="D200H-export.json",Filter="D200H layout|*.json",DefaultExt=".json",AddExtension=true,OverwritePrompt=true,RestoreDirectory=true};
            if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
            Files.Save(doc,dialog.FileName);Flag("Exported a JSON copy of the layout.");
        }
        void Revert(){
            var current=engine.Snapshot().Screen;
            if(current==null){Alert(this,"No saved layout is loaded.");return;}
            if(dirty&&!Ask(this,"Discard all unsaved changes?"))return;
            CompareRevision(current);backupRevision=null;
            doc=current.Document.Copy();selected=doc.Find(current.Page.Id);slot=step=0;imported=dirty=false;Refresh();
        }
        void SaveCurrent(){
            if(!dirty)return;
            doc.Normalize();Artwork.Validate(doc);
            var issues=Commands.Problems(doc,checks);Report();
            string warning="";
            if(issues.Count>0)warning+="\r\n\r\nAssignments to review · "+issues.Count+". Required steps with errors block that button. Missing optional apps are skipped.";
            var revision=ProfilePaths.Revision(Files.Current);
            SetDiskState(revision);Flag();
            if(externalEdit&&diskMissing)warning+="\r\n\r\nThe saved file was removed. Saving will create a new copy.";
            else if(externalEdit)warning+="\r\n\r\nThe layout file changed outside the editor. Cancel and choose Profile → Reload from disk to review it, or save this draft and back up the file on disk.";
            var live=engine.Snapshot().Screen;
            string programs=ReviewText.Describe(doc,imported);
            if(!imported&&live!=null&&programs==ReviewText.Describe(live.Document,false))programs="";
            if((programs!=""||warning!="")&&!Review.Confirm(this,"Save layout?",programs,warning,"Save"))return;
            digest=Files.Save(doc,validate:Artwork.Validate,expectedTarget:revision,expectedBackup:backupRevision);
            backupRevision=null;
            engine.Load(doc,selected.Id,digest);externalEdit=false;imported=dirty=false;Flag("Saved. Home page · ‘"+doc.Find(doc.Home).Name+"’.");
        }
    }
}
