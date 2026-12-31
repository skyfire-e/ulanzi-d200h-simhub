using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;
using System.Reflection;
using System.Reflection.Emit;
using Vovania.Deck;

// Optional developer check on Windows. The controller is never started.
// This does not install a module, open hardware, save settings or use SimHub.
internal static class WindowsSmoke
{
    sealed class NoDevice : IBackend
    {
        public void CheckFile(string f){}
        public void Open(string f,string a,Action beforeStart){throw new InvalidOperationException();}
        public IntPtr Foreground(){throw new InvalidOperationException();}
        public string ForegroundApp(IntPtr window){throw new InvalidOperationException();}
        public object HubProperty(string name){throw new InvalidOperationException();}
        public void Send(List<Stroke> k,int milliseconds,IntPtr foreground,string onlyIn,CancellationToken cancel,Action beforeDown,KeyDelivery delivery,KeyboardHold hold){throw new InvalidOperationException();}
        public void Link(string url,Action beforeStart){throw new InvalidOperationException();}
        public void HubAction(string n){throw new InvalidOperationException();}
        public void HubInput(string n){throw new InvalidOperationException();}
        public void CheckAvailable(){throw new InvalidOperationException();}
        public IPanel Connect(){throw new InvalidOperationException();}
        public LoadData? Sample(bool enabled){throw new InvalidOperationException();}
        public byte[] Reduce(byte[] data,int q)=>Artwork.Reduce(data,q);
        public void InputState(string name,bool down){throw new InvalidOperationException();}
    }
    static void Check(bool enabled,string msg){if(!enabled)throw new Exception(msg);}
    static void Draw(FrameworkElement element,int width,int height,string name){
        var size=new Size(width,height);
        element.Measure(size);element.Arrange(new Rect(size));element.UpdateLayout();
        element.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,(Action)(()=>{}));
        element.UpdateLayout();
        var target=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        target.Render(element);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(target));
        using(var stream=File.Create("build/windows-"+name+".png"))encoder.Save(stream);
    }
    static object Call(object o,string method,params object[] args){
        return o.GetType().GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(o,args);
    }
    static void AssemblyFixture(string dir,string name,string filename){
        var identity=new AssemblyName(name){Version=new Version(1,0,0,0)};
        var assembly=AppDomain.CurrentDomain.DefineDynamicAssembly(identity,AssemblyBuilderAccess.Save,dir);
        assembly.DefineDynamicModule(name,filename).DefineType("Fixture").CreateType();
        assembly.Save(filename);
    }
    static void JunctionChecks(){
        string root=Path.Combine(Path.GetTempPath(),"D200H-junction-"+Guid.NewGuid().ToString("N"));
        var links=new List<string>();
        void Link(string name,string target,bool hard=false){
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),
                "/d /c mklink "+(hard?"/H":"/J")+" \""+name+"\" \""+target+"\""){
                WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true
            };
            if(!hard)links.Add(Path.Combine(root,name));
            using(var child=Process.Start(info)){
                child.WaitForExit();
                Check(child.ExitCode==0,"create test link "+name);
            }
        }
        string dir=Directory.CreateDirectory(Path.Combine(root,"target","SimHub")).FullName;
        try{
            AssemblyFixture(dir,"SimHubWPF",Deployment.HostFile);
            AssemblyFixture(dir,"SimHub.Plugins","SimHub.Plugins.dll");
            string physical=Deployment.VerifyHost(Path.Combine(dir,Deployment.HostFile));
            var sdk=Deployment.Probe(physical);
            bool blocked=false;
            try{sdk.Require();}catch(IOException){blocked=true;}
            Check(sdk.Blocked&&blocked,"a recognized assembly without the SDK must block setup");
            Link("SimHub link",@"target\SimHub");
            Link("parent link","target");
            foreach(string prefix in new[]{"SimHub link",@"parent link\SimHub"}){
                string path=Path.Combine(root,prefix,Deployment.HostFile);
                Check(String.Equals(Deployment.VerifyHost(path),physical,StringComparison.OrdinalIgnoreCase),"resolve SimHub junction");
                bool refused=false;
                try{Deployment.VerifyHost(path,resolveLinks:false);}catch(IOException){refused=true;}
                Check(refused,"reject a junction at the DLL write boundary");
            }
            byte[] data={1,2,3};
            Files.Atomic(Path.Combine(root,"SimHub link","layout.json"),data,allowCloud:true);
            Check(File.ReadAllBytes(Path.Combine(dir,"layout.json")).SequenceEqual(data),"write data through junction");
            string docs=Directory.CreateDirectory(Path.Combine(root,"Documents")).FullName;
            Link(@"Documents\SimHub",@"target\SimHub");
            var paths=new ProfilePaths(docs,null);
            void RejectExport(string path){
                try{paths.Export(path,new byte[]{9},null);}
                catch(IOException ex)when(ex.Message.Contains("different export filename")){return;}
                throw new Exception("Export allowed a protected path "+path);
            }
            foreach(string reserved in new[]{paths.Current,paths.Previous}){
                string name=Path.GetFileName(reserved);
                var aliases=new[]{reserved,Path.Combine(dir,name),Path.Combine(root,"SimHub link",name),
                    Path.Combine(root,"parent link","SimHub",name)};
                foreach(string alias in aliases)RejectExport(alias);
                Check(!File.Exists(reserved),"an export through a junction must not create the protected layout");
                File.WriteAllBytes(reserved,data);
                foreach(string alias in aliases)RejectExport(alias);
                Check(File.ReadAllBytes(reserved).SequenceEqual(data),"an export through a junction must not replace the layout");
                string copy=Path.Combine(root,"exports",name);
                paths.Export(copy,data,null);
                Check(File.ReadAllBytes(copy).SequenceEqual(data),"separate exports remain available");
            }
            Link("other.json",@"target\SimHub\D200H.json",true);
            RejectExport(Path.Combine(root,"other.json"));
            string previous=Path.Combine(dir,"D200H.previous.json");
            File.WriteAllBytes(previous,Layout.Preset().Bytes());
            var preview=paths.ReadForSetup(previous,out string managed,out string targetRevision,out string sourceRevision);
            Check(preview!=null&&managed==paths.Previous&&sourceRevision==ProfilePaths.Revision(previous)&&
                targetRevision==ProfilePaths.Revision(paths.Current),"capture a backup selected through the physical folder");
            File.WriteAllText(Path.Combine(dir,"manifest.json"),"{\"Name\":\"Junction profile\",\"Device\":{\"Model\":\"D200H\"}}");
            Directory.CreateDirectory(Path.Combine(root,"outside"));
            File.WriteAllText(Path.Combine(root,"outside","manifest.json"),"{}");
            Link("Studio link.ulanziProfile",@"target\SimHub");
            Link(@"target\SimHub\outside link","outside");
            using(var source=new StudioSource()){
                source.Local(Path.Combine(root,"Studio link.ulanziProfile"));
                Check(source.Names.SequenceEqual(new[]{"Studio link.ulanziProfile/manifest.json"}),"read only the selected profile tree");
            }
            Directory.CreateDirectory(Path.Combine(root,"UlanziDeck"));
            Link(@"UlanziDeck\ProfilesV2","outside");
            string profile=Directory.CreateDirectory(Path.Combine(root,"Original.ulanziProfile")).FullName;
            File.WriteAllText(Path.Combine(profile,"manifest.json"),
                @"{""Name"":""Vovania"",""Device"":{""Model"":""D200H""},""Pages"":{""Current"":""A"",""Pages"":[""A"",""B"",""C""]}}");
            string[] pages={"A","B","C"};
            for(int i=0;i<pages.Length;i++){
                string page=Directory.CreateDirectory(Path.Combine(profile,"Profiles",pages[i])).FullName;
                File.WriteAllText(Path.Combine(page,"manifest.json"),
                    "{\"Controllers\":[{\"Type\":\"Keypad\",\"Actions\":{\"0_0\":{\"Action\":\"page.goto\",\"ActionParam\":{\"Page\":"+
                    (i+1)%pages.Length+"}}}}]}");
            }
            Link(@"outside\Discovered.ulanziProfile","Original.ulanziProfile");
            string discovered=Studio.Folders(root).Single();
            Check(discovered==Path.Combine(root,@"UlanziDeck\ProfilesV2\Discovered.ulanziProfile"),"discover profile through junctions");
            Check(Studio.DisplayName(discovered)=="Vovania","read discovered junction profile name");
            var importer=new Studio(bytes=>null);
            var original=importer.Import(profile);
            var viaLink=importer.Import(discovered);
            Check(original.Pages.Count==3&&original.Home==original.Pages[0].Id&&original.Used==3&&
                Commands.Problems(original,null).Count==0&&original.Bytes().SequenceEqual(viaLink.Bytes()),
                "renaming a junction preserves all Studio page IDs, home and navigation");
            string roaming=Path.Combine(root,"Roaming");
            Directory.CreateDirectory(Path.Combine(roaming,"UlanziDeck"));
            Link(@"Roaming\UlanziDeck\ProfilesV2","outside");
            string selected=Studio.Folders(root,roaming).Single();
            Check(selected==Studio.Folders(roaming,root).Single()&&Studio.DisplayName(selected)=="Vovania"&&
                importer.Import(selected).Bytes().SequenceEqual(original.Bytes()),
                "two ProfilesV2 junctions offer one usable Vovania regardless of discovery order");
            Link(@"outside\SecondAlias.ulanziProfile","Original.ulanziProfile");
            string other=Directory.CreateDirectory(Path.Combine(root,"outside","Other.ulanziProfile")).FullName;
            File.Copy(Path.Combine(profile,"manifest.json"),Path.Combine(other,"manifest.json"));
            foreach(string id in pages){
                string destination=Directory.CreateDirectory(Path.Combine(other,"Profiles",id)).FullName;
                File.Copy(Path.Combine(profile,"Profiles",id,"manifest.json"),Path.Combine(destination,"manifest.json"));
            }
            var choices=Studio.Folders(root,roaming).ToArray();
            Check(choices.Length==2&&choices.All(path=>Studio.DisplayName(path)=="Vovania")&&
                choices.Select(path=>importer.Import(path).Home).Distinct().Count()==2,
                "combine renamed profile junctions but retain a separate Vovania with identical manifests");
        }finally{
            foreach(string link in links)if(Directory.Exists(link))Directory.Delete(link);
            Directory.Delete(root,true);
        }
    }
    static IEnumerable<T> Tree<T>(DependencyObject root) where T:DependencyObject{
        if(root is T match)yield return match;
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach(var item in Tree<T>(child))yield return item;
    }
    static Layout CheckEditor(Editor editor){
        object Field(object obj,string name)=>obj.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(obj);
        var inspector=(StackPanel)Field(editor,"inspect");
        var status=(TextBlock)Field(editor,"editStatus");
        Check(status.Text.Contains("differs from")||status.Text.Contains("file is missing"),"notify when the disk has changed before first open");
        Call(editor,"Revert");
        var draft=(Layout)Field(editor,"doc");
        Check(status.Text.Contains("differs from")||status.Text.Contains("file is missing"),"revert keeps the live revision");
        bool Says(string part)=>Tree<TextBlock>(inspector).Any(x=>x.Visibility==Visibility.Visible&&x.Text.Contains(part));
        Call(editor,"PickKey",4);
        var exit=draft.Pages[0].Keys[4].Steps.Single();
        Check(exit.HoldWhilePressed&&Says("Press mode")&&Says("Release to stop")&&!Says("Key press duration"),
            "exit has a physical hold without timer");
        Call(editor,"SetTiming",exit,false,1500);
        Check(!exit.HoldWhilePressed&&exit.TimedHold&&Says("full duration")&&Says("Key press duration"),"timed hold in editor");
        var choices=(IEnumerable<KeyValuePair<string,Action>>)Call(editor,"PressModes",exit);
        choices.Single(x=>x.Key=="Tap").Value();
        Check(!exit.LongPress&&exit.PulseMs==20&&Says("Fast tap"),"switch back to the default 20 ms tap");
        Call(editor,"SetTiming",exit,false,70);
        Check(!exit.LongPress&&exit.PulseMs==70&&Says("Key press duration"),"allow a 70 ms override");
        Call(editor,"SetTiming",exit,true,0);
        Check(exit.HoldWhilePressed&&exit.PressMs==0&&!Says("Key press duration"),"restore physical hold");
        Call(editor,"PickKey",12);
        Check(Says("Fast tap")&&Says("10 ms gap"),"Sorry is a fast tap");
        Call(editor,"PickKey",2);
        Call(editor,"ShortcutTarget","test-game.exe");
        Check(Says("Only active in test-game.exe"),"shortcut target hint");
        Call(editor,"ShortcutTarget",new object[]{null});
        Check(!Says("Only active in test-game.exe")&&Says("active window"),"clear target hint in place");
        var label=Tree<TextBox>(inspector).Single(x=>x.MaxLength==128);
        label.Text=new string('x',65);
        var rendered=(TextBlock[])Field(Field(editor,"board"),"labels");
        Check(draft.Pages[0].Keys[2].Label.Length==65&&rendered[2].Text.Length==64&&Says("Panel text"),
            "long caption preview retains the uncut label");
        label.Text="short";
        Check(rendered[2].Text=="short"&&!Says("Panel text"),"trim warning clears");
        Call(editor,"PickKey",1);
        var steps=draft.Pages[0].Keys[1].Steps;
        var last=steps.Last();
        string original=last.Value;
        last.Badge=draft.Pages[0].Keys[0].Icon;
        typeof(Editor).GetField("step",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(editor,steps.Count-1);
        Call(editor,"DrawKey");
        var fields=Tree<TextBox>(inspector).Where(x=>x.MaxLength==32760).ToArray();
        Check(fields.Length==2&&fields[0].Text==original&&fields[1].Text=="","app path and arguments have separate fields");
        var path=fields[0];var args=fields[1];
        var optional=Tree<CheckBox>(inspector).Single(x=>(x.Content as TextBlock)?.Text.StartsWith("Skip this app")==true);
        Check(Says("already running")&&optional.Visibility==Visibility.Collapsed,"SimHub launch skipped");
        string badge=last.Badge;
        path.Text=@"C:\Test\S";
        Check(last.Badge==null,"incomplete edit hides a launch badge");
        path.Text=@"D:\Relocated\SIMHUBWPF.EXE";
        Check(last.Badge==badge&&Says("already running"),"typing the same executable restores its badge");
        args.Text="-option";
        Check(last.Badge==badge&&!Says("already running"),"argument-only edit must preserve the badge");
        args.Text="";
        path.Text=@"C:\Test\Other.exe";
        Check(last.Badge==null&&!Says("already running")&&optional.Visibility==Visibility.Visible,"path updates the current step");
        path.Text=original;
        args.Text="-argument";
        Check(!Says("already running")&&optional.Visibility==Visibility.Visible,"arguments change launch behavior");
        args.Text="";
        Check(last.Badge==badge&&Says("already running")&&optional.Visibility==Visibility.Collapsed,"clear arguments and restore skip and badge");
        Call(editor,"SelectPage",draft.Pages[2]);
        draft.Pages[2].Keys[11].Missing=true;
        Call(editor,"PickKey",11);
        Check(Says("icon is missing"),"missing artwork on an otherwise empty position");
        Call(editor,"ClearButton");
        Check(!draft.Pages[2].Keys[11].Missing&&draft.Pages[2].Keys[11].Empty&&!Says("icon is missing"),
            "Clear button must also clear the missing-art flag");
        return draft;
    }
    static void CheckBrokenLayout(Layout model){
        var bad=model.Copy();
        var key=bad.Pages[2].Keys[1];
        key.Icon=Convert.ToBase64String(Convert.FromBase64String(key.Icon).Take(33).ToArray());
        var path=Path.GetTempFileName();
        try{
            File.WriteAllBytes(path,bad.Bytes());
            Layout active=null;
            bool failed=false;
            try{active=Layout.LoadChecked(path,Artwork.Validate,out _);}
            catch(InvalidDataException e){failed=Ui.ErrorText(e).Contains("Page 3 · Button 2");}
            Check(active==null&&failed,"reject a PNG with an intact header and name the location before startup");
        }finally{File.Delete(path);}
    }
    [STAThread]
    static void Main(){
        JunctionChecks();
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var model=Layout.Preset();Artwork.Validate(model);CheckBrokenLayout(model);
        var sample=Convert.FromBase64String(model.Pages[0].Keys[0].Icon);
        Check(Artwork.Preview(Artwork.Prepare(sample))!=null,"WPF import");
        for(int i=1;i<=5;i++)Check(GraphicsData.IsPanelPNG(Artwork.Reduce(sample,i)),"palette");
        using(var control=new Engine(new NoDevice(),model,"revision-before-editor")){
            var editor=new Editor(control,@"C:\Test\SimHubWPF.exe");
            Draw(editor,1100,850,"fire");
            var snapshot=control.Snapshot().Screen.Document;
            var draft=CheckEditor(editor);
            foreach(var p in draft.Pages){
                Call(editor,"SelectPage",p);
                for(int i=0;i<13;i++)Call(editor,"PickKey",i);
            }
            Call(editor,"PickKey",5);Draw(editor,895,795,"gearbox");
            Check(Gearbox.IsDirect(draft.Pages[2])==false,"default gearbox mode");
            Gearbox.Switch(draft.Pages[2],true);
            Call(editor,"SelectPage",draft.Pages[2]);Call(editor,"PickKey",4);
            Draw(editor,895,830,"azom");
            Gearbox.Switch(draft.Pages[2],false);Call(editor,"PickKey",5);
            Call(editor,"Swap",5,12);Call(editor,"Swap",12,5);
            Call(editor,"Mini","stats");Call(editor,"Mini","clock");
            Call(editor,"AddOp","keys",false);
            Check(draft.Pages[2].Keys[5].Steps.Last().PressMs==20,"new keyboard action defaults to 20 ms");
            Call(editor,"MoveStep",-1);
            Draw(editor,720,990,"narrow");
            Check(snapshot.Pages[2].Keys[5].Steps.Count==1,"draft isolation");
            Call(editor,"PickKey",11);Call(editor,"AddOp","hold",false);
            Draw(editor,1100,850,"hold");
            Check(snapshot.Pages[2].Keys[11].Empty,"hold editor does not mutate live layout");
        }
        // Render the installer shell without raising Loaded or invoking installation.
        var setup=new SetupWindow(null);
        Call(setup,"LoadSource",null,"Test");
        Draw((FrameworkElement)setup.Content,1000,800,"setup");
        app.Shutdown();
        Console.WriteLine("WPF smoke passed. Six local previews in build.");
    }
}
