using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using static Vovania.Deck.Ui;

namespace Vovania.Deck
{
    internal sealed partial class Editor
    {
        static readonly string[,] kinds={
            {"keys","Keyboard shortcut"},{"app","Launch app"},{"wait","Delay"},
            {"page","Go to page"},{"once","Switch page for one action"},{"back","Back"},
            {"input","SimHub input"},{"hold","Hold SimHub input"},{"hub","SimHub action"},{"ab9","AZOM · AB9 layout"},{"url","Link or Steam game"}
        };
        void DrawKey(){
            inspect.Children.Clear();
            var k=Current;
            var edit=Dropdown("Edit",KeyMenu);
            inspect.Children.Add(Pair(Text("Button "+(slot+1),20,Title,true,6),edit));
            var limit=Text("",12,Warm,false,5);
            void ShowLabel(){
                board.Caption(slot);
                limit.Text=k.Caption.Length<=KeyDef.CaptionLimit?"":
                    "The panel uses up to "+KeyDef.CaptionLimit+" characters. The full label stays in the layout. Panel text · "+k.PanelCaption;
                limit.Visibility=limit.Text==""?Visibility.Collapsed:Visibility.Visible;
            }
            Action refreshBadges=null;
            var label=Entry(k.Label,x=>{k.Label=x;ShowLabel();refreshBadges?.Invoke();Change();},128);
            var art=Btn("",ChooseIcon,false,"Choose image");
            art.Width=art.Height=72;art.Margin=M(0,0,13,0);art.Padding=new Thickness(3);
            art.Content=string.IsNullOrEmpty(k.Icon)?(UIElement)Text("＋",24,Muted):Icon(k.Icon,64);
            var imageLine=new DockPanel{LastChildFill=true,Margin=M(0,6,0,4)};
            DockPanel.SetDock(art,Dock.Left);imageLine.Children.Add(art);
            imageLine.Children.Add(Stack(Section("Button label"),label));
            inspect.Children.Add(imageLine);inspect.Children.Add(limit);ShowLabel();
            var clearArt=Btn("Remove",()=>{k.Icon=null;k.Missing=false;KeyChanged();});
            clearArt.IsEnabled=!string.IsNullOrEmpty(k.Icon)||k.Missing;
            inspect.Children.Add(Row(Btn("Choose icon",ChooseIcon),clearArt));
            if(k.Missing)inspect.Children.Add(Text("This icon is missing from the export. Choose an image file.",13,Warm));
            inspect.Children.Add(Divider());
            var add=Dropdown("+ Add step",()=>StepOptions(false),true);
            step=Math.Max(0,Math.Min(step,k.Steps.Count-1));
            inspect.Children.Add(Pair(Text("Actions  ·  "+k.Steps.Count,16,Title,true,6),add));
            if(k.Steps.Count==0){
                inspect.Children.Add(Text("Add a shortcut, an app or a page switch. Steps run in order.",13,Muted,false,10));
                inspect.Children.Add(Row(Btn("Keys",()=>AddOp("keys",false)),Btn("App",()=>AddOp("app",false)),Btn("Page",()=>AddOp("page",false))));
            }else{
                if(!k.Steps.Any(op=>op.Kind=="hold"||op.HoldWhilePressed)){
                    inspect.Children.Add(Toggle("Hold for 0.8 s, then release to run",k.Confirm,value=>{
                        k.Confirm=value;Change();board.Caption(slot);
                    }));
                }
                var list=new StackPanel();
                Action refreshRow=null;
                for(int i=0;i<k.Steps.Count;i++){
                    int pos=i;var item=k.Steps[i];bool active=i==step;
                    var row=Btn("",()=>{step=pos;DrawKey();});
                    row.Background=active?Raised:Field;row.Margin=M(0,0,0,4);
                    row.BorderBrush=active?Accent:Line;row.Padding=M(8,5,8,5);
                    row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    var line=new DockPanel{LastChildFill=true};
                    var number=Text((pos+1).ToString("00"),12,active?Accent:Dim,true);number.Width=27;
                    DockPanel.SetDock(number,Dock.Left);line.Children.Add(number);
                    FrameworkElement badge=null;
                    string shownBadge=null;
                    void RefreshBadge(){
                        string next=AppPathEdit.DisplayBadge(k,pos);
                        if(next==shownBadge)return;
                        if(badge!=null){line.Children.Remove(badge);badge=null;}
                        shownBadge=next;
                        if(string.IsNullOrEmpty(next))return;
                        badge=Icon(next,19);badge.Margin=M(0,0,8,0);
                        DockPanel.SetDock(badge,Dock.Left);line.Children.Insert(1,badge);
                    }
                    RefreshBadge();
                    refreshBadges+=RefreshBadge;
                    var text=Text(Files.Clip(item.Title(doc),92),13,active?Title:Muted,active);
                    text.TextTrimming=TextTrimming.CharacterEllipsis;text.TextWrapping=TextWrapping.NoWrap;
                    if(active)refreshRow=()=>{
                        text.Text=Files.Clip(item.Title(doc),92);
                        row.ToolTip=Files.Clip(item.Title(doc),300);
                        RefreshBadge();
                        ShowLabel();
                    };
                    line.Children.Add(text);row.Content=line;
                    row.ToolTip=Files.Clip(item.Title(doc),300);
                    list.Children.Add(row);
                }
                var actions=Scroll(list);actions.MaxHeight=259;
                int currentStep=step;
                actions.Loaded+=(s,e)=>actions.ScrollToVerticalOffset(Math.Max(0,(currentStep-4)*36));
                inspect.Children.Add(actions);
                var up=Btn("↑",()=>MoveStep(-1),false,"Move up");
                var down=Btn("↓",()=>MoveStep(1),false,"Move down");
                up.IsEnabled=step>0;down.IsEnabled=step+1<k.Steps.Count;
                inspect.Children.Add(Row(up,down,Dropdown("Type",()=>StepOptions(true)),Btn("Delete step",()=>{
                    if(k.Steps.Count>1||Ask(this,"Delete this button's only action?")){k.Steps.RemoveAt(step);KeyChanged();}
                })));
                inspect.Children.Add(Gap(6));
                DrawFields(k.Steps[step],refreshRow);
            }
        }
        IEnumerable<KeyValuePair<string,Action>> KeyMenu(){
            yield return Choice("Copy",()=>{copied=Current.Copy();Flag("Button copied.");});
            if(copied!=null)yield return Choice("Paste",()=>{
                if(!Current.Empty&&!Ask(this,"Replace button "+(slot+1)+"?"))return;
                selected.Keys[slot]=copied.Copy();step=0;KeyChanged();
            });
            yield return Choice("Clear button",ClearButton);
        }
        void ClearButton(){
            if(Current.Empty&&!Current.Missing)return;
            if(!Current.Empty&&!Ask(this,"Remove the icon, label and all actions from button "+(slot+1)+"?"))return;
            selected.Keys[slot]=new KeyDef();step=0;KeyChanged();
        }
        void ChooseIcon(){
            var file=Pick(this,"Button image",ImageFilter);
            if(file==null)return;
            Current.Icon=Artwork.Prepare(Files.Read(file,Files.PictureLimit));Current.Missing=false;KeyChanged();
        }
        void KeyChanged(){
            if(Current.Steps.Count==0||Current.Steps.Any(op=>op.Kind=="hold"||op.HoldWhilePressed))Current.Confirm=false;
            Change();board.Update(slot);DrawKey();DrawOptions();Report();
        }
        void MoveStep(int offset){
            int next=step+offset;
            if(next<0||next>=Current.Steps.Count)return;
            var x=Current.Steps[step];Current.Steps.RemoveAt(step);Current.Steps.Insert(next,x);step=next;KeyChanged();
        }
        IEnumerable<KeyValuePair<string,Action>> StepOptions(bool replace){
            for(int i=0;i<kinds.GetLength(0);i++){
                string kind=kinds[i,0];
                yield return Choice(kinds[i,1],()=>AddOp(kind,replace));
            }
        }
        void AddOp(string kind,bool replace){
            if(((kind=="hold"||kind=="ab9")&&Current.Steps.Count>(replace?1:0))||(!replace&&Current.Steps.Any(x=>x.Kind=="hold"||x.Kind=="ab9"||x.HoldWhilePressed))){
                Alert(this,"Use a separate button for Hold while pressed, a held SimHub input or an AB9 layout. Switch to Tap to add more steps.");return;
            }
            if(!replace && Current.Steps.Count>=80){Alert(this,"A button can have up to 80 steps.");return;}
            if(replace && Current.Steps[step].Kind==kind)return;
            var op=new Op{Kind=kind};
            switch(kind){
                case "keys":op.PressMs=KeyTiming.Fast;break;
                case "wait":op.Value="200";break;
                case "ab9":op.Value="";break;
                case "page":case "once":op.Value=doc.Pages.FirstOrDefault(p=>p!=selected)?.Id??doc.Home;break;
                case "input":case "hold":op.Value="Page"+(doc.Pages.IndexOf(selected)+1)+"_Key"+(slot+1);break;
                case "app":
                    var path=Pick(this,"App to launch",AppFilter,true);
                    if(path==null)return;
                    op.Value=path;break;
            }
            if(replace)Current.Steps[step]=op;
            else{Current.Steps.Add(op);step=Current.Steps.Count-1;}
            KeyChanged();
        }
        void SetTiming(Op op,bool physical,int ms){
            if(physical&&Current.Steps.Count!=1){
                Alert(this,"Hold while pressed needs a button with just one keyboard shortcut.");return;
            }
            if(physical&&Current.Confirm&&!Ask(this,"Hold while pressed starts on button down. Remove the 0.8 s release confirmation?"))return;
            op.HoldWhilePressed=physical;
            op.PressMs=physical?0:ms;
            KeyChanged();
        }
        IEnumerable<KeyValuePair<string,Action>> PressModes(Op op){
            yield return Choice("Tap",()=>{if(op.LongPress)SetTiming(op,false,KeyTiming.Fast);});
            if(Current.Steps.Count==1)
                yield return Choice("Hold while pressed",()=>{if(!op.HoldWhilePressed)SetTiming(op,true,0);});
            yield return Choice("Timed hold",()=>{if(!op.TimedHold)SetTiming(op,false,1500);});
        }
        void DrawTiming(Op op){
            var mode=Dropdown(op.HoldWhilePressed?"Hold while pressed":op.TimedHold?"Timed hold":"Tap",()=>PressModes(op));
            var group=Row(Stack(Section("Press mode"),mode));
            if(!op.HoldWhilePressed){
                var choices=op.TimedHold?new[]{750,1000,1500,2000,2500,3000,3500,4000,4500,5000}:
                    new[]{20,30,40,50,70,100,150,200,300,500};
                var duration=Dropdown(op.PulseMs+" ms",()=>choices.Select(ms=>
                    Choice(ms+" ms"+(ms==KeyTiming.Fast?" · Default":""),()=>SetTiming(op,false,ms))));
                group.Children.Add(Stack(Section("Key press duration"),duration));
            }
            inspect.Children.Add(group);
        }
        void DrawFields(Op op,Action refreshRow){
            int n=step;
            string name=Enumerable.Range(0,kinds.GetLength(0)).Where(i=>kinds[i,0]==op.Kind).Select(i=>kinds[i,1]).FirstOrDefault();
            inspect.Children.Add(Section("Step "+(n+1)+"   /   "+(name??"Replace this action")));
            var note=Text("",12,Muted,false,4);
            var error=Text("",12,Warm,false,5);
            CheckBox optional=null;
            void AppNote(){
                optional.Visibility=op.IsHub?Visibility.Collapsed:Visibility.Visible;
                note.Text=op.IsHub?"SimHub is already running. This step will be skipped.":
                    op.NeedsLocation?"Browse for "+op.ProgramName+". "+(op.Optional?"This step is skipped until configured.":"This button is inactive until its required apps are configured."):
                    op.Optional?"If this app is missing, the macro continues with the next step.":
                    "A missing required app stops the whole macro before it starts.";
            }
            Action check=()=>{
                try{Commands.Validate(doc,op,checks);error.Text="";}
                catch(FileNotFoundException)when(op.Optional){error.Text="Optional file missing. This step will be skipped.";}
                catch(Exception e){error.Text=e.Message;}
                error.Visibility=error.Text==""?Visibility.Collapsed:Visibility.Visible;
            };
            var pathEdit=op.Kind=="app"?new AppPathEdit(op):null;
            Action update=()=>{
                if(pathEdit!=null)AppNote();
                refreshRow();Change();check();
                // Do not repeatedly scan all launch paths while typing.
                warnings.Children.Clear();
            };
            var input=Entry(op.Value,v=>{
                if(pathEdit==null)op.Value=v;else pathEdit.Set(v);
                update();
            },op.Kind=="keys"?256:32760);
            input.LostKeyboardFocus+=(s,e)=>{check();Report();};
            switch(op.Kind){
                case "keys":
                    inspect.Children.Add(Pair(input,Btn("Record",()=>{
                        string chord=Record();if(chord!=null)input.Text=chord;
                    }),0,6));
                    DrawTiming(op);
                    int afterLaunch=Commands.ShortcutAfterLaunch(Current);
                    if(afterLaunch>=0&&(afterLaunch<=n||string.IsNullOrEmpty(selected.OnlyIn))){
                        note.Text=string.IsNullOrEmpty(selected.OnlyIn)?
                            "Choose an EXE under ‘Send shortcuts to’. This macro cannot run without a target.":
                            "The first shortcut after an app or link opens waits up to two seconds for "+selected.OnlyIn+". Later shortcuts require the same active window. Skipping an app keeps the original target.";
                        if(string.IsNullOrEmpty(selected.OnlyIn))note.Foreground=Warm;
                    }else{
                        string help=op.HoldWhilePressed?
                            "Press to hold the keys. Release to stop. Changing window or page also releases them. Safety limit · 60 s.":
                            op.TimedHold?"A tap holds the keys for the full duration, even after you lift your finger.":
                            op.PulseMs==KeyTiming.Fast?"Fast tap · 20 ms down, 10 ms gap. If the game misses a tap, try 40 or 70 ms.":
                            "Enter a shortcut such as Ctrl+Shift+S or record one.";
                        note.Text=help+" "+(string.IsNullOrEmpty(selected.OnlyIn)?"Sent to the active window.":"Only active in "+selected.OnlyIn+".");
                    }
                    break;
                case "app":
                    inspect.Children.Add(Pair(input,Btn("Browse",()=>{
                        var file=Pick(this,"App or shortcut",AppFilter,true);if(file==null)return;
                        pathEdit.Set(file);KeyChanged();
                    }),0,6));
                    inspect.Children.Add(Section("EXE arguments (optional)"));
                    var args=Entry(op.Args,v=>{op.Args=v;update();});
                    args.LostKeyboardFocus+=(s,e)=>{check();Report();};
                    inspect.Children.Add(args);
                    optional=Toggle("Skip this app if its file is missing",op.Optional,
                        value=>{op.Optional=value;AppNote();Change();check();Report();});
                    inspect.Children.Add(optional);AppNote();
                    break;
                case "page":case "once":
                    var picker=Dropdown(Files.Clip(doc.Find(op.Value)?.Name??"Choose a page",28),
                        ()=>doc.Pages.Select(p=>Choice(p.Name,()=>{op.Value=p.Id;KeyChanged();})));
                    inspect.Children.Add(Row(picker));
                    note.Text=op.Kind=="once"?"The panel returns to the previous page after the first action.":
                        "The page stays open until you switch pages.";
                    break;
                case "back":note.Text="Return to the previous page, or to the home page if there is no previous page.";break;
                case "wait":inspect.Children.Add(input);note.Text="Delay in milliseconds. Enter 1000 for one second.";break;
                case "input":inspect.Children.Add(input);note.Text="Name the input with Latin letters. Open Controls and events in SimHub and press the physical button to bind it.";break;
                case "hold":inspect.Children.Add(input);note.Text="Bind this input in SimHub for push-to-talk or another held control. It releases on button up, page change, disconnect or after 60 seconds.";break;
                case "ab9":
                    inspect.Children.Add(Row(Dropdown(Gearbox.Find(op.Value)?.Label??"Choose layout",
                        ()=>Gearbox.Modes.Select(m=>Choice(m.Label,()=>{op.Value=m.Id;KeyChanged();})))));
                    note.Text="Switch the AZOM profile through SimHub, even in the background. The plugin checks the reported layout. It never sends a fallback shortcut.";
                    break;
                case "hub":inspect.Children.Add(input);note.Text="Enter a full SimHub action name such as D200HPlugin.NextPage. Find available actions in Controls and events.";break;
                case "url":inspect.Children.Add(input);note.Text="Enter an HTTP or HTTPS address or a Steam link such as steam://run/12345.";break;
                default:note.Text="Action ‘"+Files.Clip(op.Value,100)+"’ is unknown. Choose a new type or delete this step.";break;
            }
            inspect.Children.Add(note);inspect.Children.Add(error);check();
        }
        string Record(){
            var w=Dialog(this,"Record shortcut",420);
            string result=null;
            var text=Text("Press the shortcut",21,Accent,true,12);
            var done=Btn("Apply",()=>w.DialogResult=true,true);
            done.IsEnabled=false;
            var enterChoices=Row();
            enterChoices.Visibility=Visibility.Collapsed;
            var body=Stack(text,Text("Recording is active while this window is open. Hold modifiers while pressing the main key.",14,Muted,false,14),
                enterChoices,Row(done,Btn("Cancel",()=>w.DialogResult=false)));
            body.Margin=new Thickness(22);w.Content=body;
            w.PreviewKeyDown+=(s,e)=>{
                e.Handled=true;
                var key=e.Key==Key.System?e.SystemKey:e.Key;
                int vk=KeyInterop.VirtualKeyFromKey(key);
                if(e.IsRepeat||vk==0||vk==91||vk==92||vk==16||vk==17||vk==18||(vk>=160&&vk<=165))return;
                var held=new HashSet<int>();
                foreach(int code in new[]{160,161,162,163,164,165,91,92})
                    if(Keyboard.IsKeyDown(KeyInterop.KeyFromVirtualKey(code)))held.Add(code);
                void DisplayKey(bool? extended){
                    try{
                        result=Shortcuts.Recorded(vk,extended,held.Contains);
                        text.Text=result;done.IsEnabled=true;
                    }catch(FormatException ex){result=null;text.Text=ex.Message;done.IsEnabled=false;}
                }
                enterChoices.Children.Clear();
                enterChoices.Visibility=vk==13?Visibility.Visible:Visibility.Collapsed;
                bool? keypad=null;
                if(vk==13){
                    var message=ComponentDispatcher.CurrentKeyboardMessage;
                    if(message.hwnd==new WindowInteropHelper(w).Handle&&message.time==e.Timestamp)
                        keypad=Shortcuts.ExtendedEnter(message.message,message.wParam.ToInt64(),message.lParam.ToInt64());
                    // A host can forward a WPF key without its underlying MSG.
                    // Keep the modifier sample and let the user resolve Enter.
                    enterChoices.Children.Add(Btn("Enter",()=>DisplayKey(false)));
                    enterChoices.Children.Add(Btn("NumEnter",()=>DisplayKey(true)));
                }
                DisplayKey(keypad);
            };
            return w.ShowDialog()==true?result:null;
        }
    }
}
