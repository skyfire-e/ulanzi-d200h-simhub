using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Vovania.Deck
{
    internal struct Stroke
    {
        internal readonly ushort Vk;
        internal readonly bool Extended;
        internal Stroke(int code,bool extended){Vk=(ushort)code;Extended=extended;}
    }

    internal static class Shortcuts
    {
        static readonly Dictionary<string,int> Keys=Map();
        static Dictionary<string,int> Map()
        {
            var dict=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            Action<int,string> add=(n,s)=>{foreach(var x in s.Split('|'))dict[x]=n;};
            add(8,"back|backspace");add(9,"tab");add(13,"enter|return|numEnter|ввод");
            add(16,"shift");add(17,"ctrl|control");add(18,"alt|option");add(19,"pause|break");
            add(20,"caps|capslock|capital");add(27,"escape|esc");add(32,"space|spacebar|пробел");
            add(33,"pgup|pageup|prior");add(34,"pgdown|pgdn|pagedown|nextpage");add(35,"end");add(36,"home");
            add(37,"left|arrowleft|влево");add(38,"up|arrowup|вверх");add(39,"right|arrowright|вправо");add(40,"down|arrowdown|вниз");
            add(44,"snapshot|printscreen|print|prtsc|prtscr");add(45,"insert|ins");add(46,"delete|del|удалить");
            add(91,"lwin|win|windows|cmd|meta|super");add(92,"rwin");add(93,"menu|apps");
            add(106,"multiply|num*|nummultiply");add(107,"add|num+|numadd");add(109,"subtract|num-|numsubtract");
            add(110,"decimal|num.|numdecimal");add(111,"divide|num/|numdivide");
            add(144,"numlock");add(145,"scrolllock|scroll");
            add(160,"lshift|leftshift");add(161,"rshift|rightshift");add(162,"lctrl|leftctrl");add(163,"rctrl|rightctrl");
            add(164,"lalt|leftalt");add(165,"ralt|rightalt");
            add(173,"volumemute|volumnmute|mute");add(174,"volumedown|volumndown");add(175,"volumeup|volumnup");
            add(176,"medianexttrack|nexttrack|next");add(177,"mediaprevioustrack|prevtrack|previoustrack|prev");
            add(178,"mediastop|stoptrack|stop");add(179,"mediaplaypause|playpause");
            add(186,";|semicolon|oem1|oemsemicolon");add(187,"=|equal|plus|equals|oemplus");add(188,",|comma|oemcomma");
            add(189,"-|minus|oemminus");add(190,".|period|dot|oemperiod");add(191,"/|slash|oem2|oemquestion");
            add(192,"\u0060|grave|tilde|oem3|oemtilde");add(219,"[|bracketleft|oem4|oemopenbrackets");
            add(220,"\\|backslash|oem5|oempipe");add(221,"]|bracketright|oem6|oemclosebrackets");add(222,"'|quote|apostrophe|oem7|oemquotes");
            for(int i=1;i<=24;i++)dict["F"+i]=111+i;
            for(int i=0;i<10;i++){dict["Num"+i]=96+i;dict["D"+i]=dict[i.ToString()]=48+i;}
            for(int i=65;i<=90;i++)dict[((char)i).ToString()]=i;
            var russian="ёйцукенгшщзхъфывапролджэячсмитьбю";var us="\u0060qwertyuiop[]asdfghjkl;'zxcvbnm,.";
            for(int i=0;i<russian.Length;i++)dict[russian[i].ToString()]=dict[us[i].ToString()];
            return dict;
        }
        internal static string Name(int vk)
        {
            if(vk>=48 && vk<=90)return ((char)vk).ToString();
            if(vk>=96&&vk<=105)return "Num"+(vk-96);
            if(vk>=112&&vk<=135)return "F"+(vk-111);
            if(vk==107)return "NumAdd";
            foreach(var pair in Keys){
                if(pair.Value==vk&&pair.Key.Length>0){
                    string key=pair.Key;return char.ToUpperInvariant(key[0])+key.Substring(1);
                }
            }
            return null;
        }
        // WPF reports both Enter keys as VK_RETURN. The native keyboard
        // message distinguishes the numeric keypad by bit 24.
        internal static bool? ExtendedEnter(int message,long key,long flags){
            if((message!=0x100&&message!=0x104)||key!=13)return null;
            return (flags&(1L<<24))!=0;
        }
        internal static string Recorded(int vk,bool? extended,Func<int,bool> down){
            var parts=new List<string>();
            void Add(int code,string name){if(down(code))parts.Add(name);}
            Add(162,"LCtrl");Add(163,"RCtrl");
            Add(160,"LShift");Add(161,"RShift");
            Add(164,"LAlt");Add(165,"RAlt");
            Add(91,"LWin");Add(92,"RWin");
            if(vk==13&&!extended.HasValue)throw new FormatException("Choose Enter or NumEnter.");
            string last=vk==13?(extended.Value?"NumEnter":"Enter"):Name(vk);
            if(last==null)throw new FormatException("Enter this key manually.");
            parts.Add(last);
            string result=string.Join("+",parts);
            Parse(result);
            return result;
        }
        internal static List<Stroke> Parse(string chord)
        {
            string s=(chord??"").Trim().ToLowerInvariant().Replace("numpad","num").Replace("_","");
            if(s=="" || s.Length>256)throw new FormatException("Enter a keyboard shortcut.");
            if(s.EndsWith("num+",StringComparison.Ordinal))s=s.Substring(0,s.Length-1)+"add";
            else if(s.EndsWith("++",StringComparison.Ordinal)||s=="+")s=s.Substring(0,s.Length-1)+"plus";
            string[] parts=s.Split('+');
            if(parts.Length==1 && !Keys.ContainsKey(s.Replace(" ","")))parts=s.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length<1 || parts.Length>8)throw new FormatException("Enter one to eight keys.");
            var list=new List<Stroke>();
            foreach(var part in parts){
                string key=part.Trim().Replace(" ","");
                if(!Keys.TryGetValue(key,out int vk))throw new FormatException("Unknown key ‘"+Files.Clip(part,30)+"’.");
                bool ext=(vk>=33&&vk<=40)||(vk>=44&&vk<=46)||(vk>=91&&vk<=93)||vk==111||vk==144||vk==163||vk==165||(vk>=173&&vk<=179)||key=="numenter";
                if(list.Any(k=>k.Vk==vk && k.Extended==ext))throw new FormatException("The shortcut contains a duplicate key.");
                list.Add(new Stroke(vk,ext));
            }
            for(int generic=16;generic<=18;generic++){
                int left=160+2*(generic-16);
                if(list.Any(k=>k.Vk==generic)&&list.Any(k=>k.Vk==left||k.Vk==left+1))
                    throw new FormatException("Choose a modifier once, either generic or left / right.");
            }
            return list;
        }
    }

    internal interface IActions
    {
        void CheckFile(string path);
        void Open(string file,string args,Action beforeStart);
        void Link(string url,Action beforeStart);
        IntPtr Foreground();
        void Send(List<Stroke> chord,int milliseconds,IntPtr foreground,string onlyIn,CancellationToken cancel,Action beforeDown,KeyDelivery delivery,KeyboardHold hold);
        void HubAction(string name);
        void HubInput(string name);
    }
    internal sealed class Problem
    {
        internal Sheet Page;
        internal int Slot;
        internal int Step;
        internal string Text;
        internal bool Optional;
        internal bool Blocks=>Step>=0&&!Optional;
        public override string ToString()=>Page.Name+" · Button "+(Slot+1)+(Step>=0?" · Step "+(Step+1):"")+" — "+Text;
    }
    internal static class Commands
    {
        internal static bool ValidProgramName(string name)
        {
            return name!=null && name.Length>4 && name.Length<=255 && name==name.Trim() &&
                name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) && !name.Any(char.IsControl) &&
                name.IndexOfAny(new[]{'/','\\',':','|','?','*','"','<','>'})<0;
        }
        internal static string RawName(int slot)=>"Button"+(slot+1).ToString("00",CultureInfo.InvariantCulture);
        internal static bool ValidInput(string name)=>Regex.IsMatch(name??"", @"\A[A-Za-z0-9_\-]{1,60}\z");
        internal static bool IsRaw(string name)=>Regex.IsMatch(name??"",@"\AButton(?:0[1-9]|1[0-3])\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static int ShortcutAfterLaunch(KeyDef key){
            int launch=key.Steps.FindIndex(s=>s.Kind=="url"||s.Kind=="app"&&!s.IsHub);
            return launch<0?-1:key.Steps.FindIndex(launch+1,s=>s.Kind=="keys");
        }
        static void CheckButton(KeyDef key,string onlyIn)
        {
            if(key.Steps.Any(s=>s.HoldWhilePressed)&&(key.Steps.Count!=1||key.Confirm))
                throw new FormatException("Hold while pressed needs one step and no release confirmation.");
            if(key.Steps.Count>1&&key.Steps.Any(s=>s.Kind=="hold"))
                throw new FormatException("A held input must be the only step on its button.");
            if(key.Steps.Count>1&&key.Steps.Any(s=>s.Kind=="ab9"))
                throw new FormatException("An AB9 layout must be the only step on its button.");
            if(!ValidProgramName(onlyIn)&&ShortcutAfterLaunch(key)>=0)
                throw new FormatException("Choose an EXE under ‘Send shortcuts to’ before using keys after an app or link.");
        }
        internal static bool UrlOk(string s)
        {
            if(string.IsNullOrEmpty(s)||s.IndexOfAny(new[]{'\0','\r','\n','\t','"','\\'})>=0)return false;
            if(Regex.IsMatch(s,@"\Asteam://(?:rungameid|run)/[0-9]{1,20}\z",RegexOptions.CultureInvariant))return true;
            return Uri.TryCreate(s,UriKind.Absolute,out Uri u) && (u.Scheme=="http"||u.Scheme=="https") && u.UserInfo=="" && u.Host!="";
        }
        internal static string Resolve(string raw)
        {
            string p=Environment.ExpandEnvironmentVariables((raw??"").Trim()).Replace('/','\\');
            if(p.Length<4 || !((p[0]>='A'&&p[0]<='Z')||(p[0]>='a'&&p[0]<='z')) || p[1]!=':' || p[2]!='\\' ||
               p.IndexOf(':',2)>=0 || p.IndexOfAny(new[]{'|','?','*','"','<','>','\r','\n','\0'})>=0 ||
               !(p.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)))
                throw new FormatException("Choose a local EXE or LNK file.");
            return p;
        }
        internal static int WaitMs(string value)
        {
            if(!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int ms)||ms<0||ms>600000)
                throw new FormatException("Enter a delay from 0 to 600,000 ms.");
            return ms;
        }
        internal static void Validate(Layout l,Op s,IActions host)
        {
            if(s.HoldWhilePressed&&(s.Kind!="keys"||s.PressMs!=0))throw new FormatException("Hold while pressed cannot also use a timer.");
            if(s.Optional&&s.Kind!="app")throw new FormatException("Only a launch step can skip a missing file.");
            switch(s.Kind){
                case "keys":
                    Shortcuts.Parse(s.Value);
                    if(!s.HoldWhilePressed&&!KeyTiming.Valid(s.PulseMs))throw new FormatException("Choose a key press from 20 to 5,000 ms.");
                    break;
                case "wait":WaitMs(s.Value);break;
                case "app":
                    if(s.IsHub)break;
                    if(s.NeedsLocation){
                        if(!string.IsNullOrEmpty(s.Args))
                            throw new FormatException("Choose a local EXE before adding arguments.");
                        throw new FileNotFoundException("Choose the location of "+s.ProgramName+".");
                    }
                    var p=Resolve(s.Value);
                    if(!string.IsNullOrEmpty(s.Args) && !p.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))throw new FormatException("Only EXE files accept arguments.");
                    host.CheckFile(p);
                    break;
                case "url":if(!UrlOk(s.Value))throw new FormatException("Enter an HTTP, HTTPS or Steam game link.");break;
                case "page":case "once":if(l.Find(s.Value)==null)throw new FormatException("Choose a destination page.");break;
                case "back":break;
                case "ab9":
                    if(Gearbox.Find(s.Value)==null)throw new FormatException("Choose a supported AB9 layout.");
                    break;
                case "input":case "hold":
                    if(!ValidInput(s.Value))throw new FormatException("Use Latin letters, digits, hyphens or underscores for the input name.");
                    if(l.PublishInputs&&IsRaw(s.Value))throw new FormatException("Button01–Button13 are already sent by this profile. Choose another input name.");
                    break;
                case "hub":
                    if(string.IsNullOrWhiteSpace(s.Value) || s.Value.IndexOf('.')<1 || s.Value.Length>220 || s.Value.Any(char.IsControl))
                        throw new FormatException("Enter the full SimHub action name, including the plugin name.");
                    break;
                default:throw new FormatException("Replace action ‘"+Files.Clip(s.Value,80)+"’.");
            }
        }
        internal static List<Problem> Problems(Layout l,IActions host)
        {
            var result=new List<Problem>();
            foreach(var p in l.Pages) for(int i=0;i<13;i++){
                var k=p.Keys[i];
                if(k.Missing)result.Add(new Problem{Page=p,Slot=i,Step=-1,Text="The icon is missing. Choose another image in the editor."});
                try{CheckButton(k,p.OnlyIn);}
                catch(FormatException ex){
                    int step=k.Steps.FindIndex(s=>s.HoldWhilePressed||s.Kind=="hold"||s.Kind=="ab9");
                    result.Add(new Problem{Page=p,Slot=i,Step=step>=0?step:ShortcutAfterLaunch(k),Text=ex.Message});
                }
                for(int j=0;j<k.Steps.Count;j++){
                    try{Validate(l,k.Steps[j],host);}
                    catch(FileNotFoundException)when(k.Steps[j].Optional){
                        result.Add(new Problem{Page=p,Slot=i,Step=j,Optional=true,Text=k.Steps[j].NeedsLocation?"Choose "+k.Steps[j].ProgramName+" or leave this optional app unconfigured to skip it.":"Optional app missing. This step will be skipped."});
                    }
                    catch(Exception ex){result.Add(new Problem{Page=p,Slot=i,Step=j,Text=ex.Message});}
                }
            }
            return result;
        }
        static IntPtr WaitForTarget(IActions h,string exe,CancellationToken cancel)
        {
            if(!(h is IBackend backend)||!ValidProgramName(exe))
                throw new InvalidOperationException("Cannot verify the shortcut target.");
            var limit=Stopwatch.StartNew();
            IntPtr last=IntPtr.Zero;
            while(limit.ElapsedMilliseconds<2000){
                cancel.ThrowIfCancellationRequested();
                IntPtr window=h.Foreground();
                if(window!=IntPtr.Zero&&string.Equals(backend.ForegroundApp(window),exe,StringComparison.OrdinalIgnoreCase)){
                    if(window==last&&window==h.Foreground()&&limit.ElapsedMilliseconds<2000)return window;
                    last=window;
                }else last=IntPtr.Zero;
                if(cancel.WaitHandle.WaitOne(50))cancel.ThrowIfCancellationRequested();
            }
            throw new InvalidOperationException(exe+" did not become active within two seconds. Shortcut skipped.");
        }
        internal static int Run(Layout l,KeyDef k,IActions h,Action<Op> navigate,CancellationToken cancel,
            IntPtr? foreground=null,string onlyIn=null,Action<KeyDelivery> sent=null,Action beforeDown=null,Action<string> pulse=null,
            Action<int> plannedDelay=null,KeyboardHold hold=null)
        {
            // Validate every required step before starting any program.
            // Skipping is opt-in and limited to absent launch targets.
            CheckButton(k,onlyIn);
            if((hold?.Physical==true)!=k.Steps.Any(op=>op.HoldWhilePressed))
                throw new InvalidOperationException("Hold while pressed requires a physical button.");
            bool launched=false;
            var omitted=new HashSet<Op>();
            foreach(var op in k.Steps){
                cancel.ThrowIfCancellationRequested();
                try{Validate(l,op,h);}
                catch(FileNotFoundException)when(op.Optional&&op.Kind=="app"){omitted.Add(op);}
            }
            foreach(var op in k.Steps){
                cancel.ThrowIfCancellationRequested();
                if(omitted.Contains(op))continue;
                switch(op.Kind){
                    case "app":
                        if(!op.IsHub){
                            try{h.Open(Resolve(op.Value),op.Args??"",beforeDown);launched=true;}
                            catch(FileNotFoundException)when(op.Optional){omitted.Add(op);}
                        }
                        break;
                    case "keys":
                        if(launched){foreground=WaitForTarget(h,onlyIn,cancel);launched=false;}
                        else if(!foreground.HasValue)foreground=h.Foreground();
                        var delivery=new KeyDelivery();
                        try{
                            h.Send(Shortcuts.Parse(op.Value),op.PulseMs,foreground.Value,onlyIn,cancel,beforeDown,delivery,op.LongPress?hold:null);
                            delivery.Completed=true;
                        }finally{sent?.Invoke(delivery);}
                        break;
                    case "wait":
                        int delay=WaitMs(op.Value);
                        plannedDelay?.Invoke(delay);
                        if(cancel.WaitHandle.WaitOne(delay))cancel.ThrowIfCancellationRequested();
                        break;
                    case "page":case "back":case "once":navigate(op);break;
                    case "input":
                        if(pulse!=null)pulse(op.Value);
                        else {
                            (h as IInputRegistry)?.Register(op.Value);
                            beforeDown?.Invoke();h.HubInput(op.Value);
                        }
                        break;
                    case "hold":throw new InvalidOperationException("A held input requires a physical button.");
                    case "ab9":throw new InvalidOperationException("An AB9 layout requires a direct SimHub action.");
                    case "hub":beforeDown?.Invoke();h.HubAction(op.Value);break;
                    case "url":h.Link(op.Value,beforeDown);launched=true;break;
                }
            }
            return omitted.Count;
        }
    }
}
