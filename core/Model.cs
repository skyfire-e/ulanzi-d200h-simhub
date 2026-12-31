using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Vovania.Deck
{
    internal static class Files
    {
        // The build tools check this marker against both embedded layouts.
        internal const string Edition = "Public";
        internal static bool IsPersonal => Edition=="Personal";
        internal const string PluginFile = "Vovania.D200H.dll";
        internal const string SetupName = "D200H · SimHub";
        internal const int Limit = 64 * 1024 * 1024;
        internal const int PictureLimit = 8 * 1024 * 1024;
        internal const int ArchiveLimit = 128 * 1024 * 1024;
        internal static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static readonly Lazy<ProfilePaths> paths=new Lazy<ProfilePaths>(()=>new ProfilePaths(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments,Environment.SpecialFolderOption.DoNotVerify),Local));
        internal static ProfilePaths Profiles=>paths.Value;
        internal static string Current=>Profiles.Current;
        internal static string Previous=>Profiles.Previous;
        internal static string Legacy => Path.Combine(Local,"D200H Desk","layout.json");

        internal static string Hash(byte[] bytes)
        {
            using(var h=SHA256.Create()) return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }
        internal static byte[] Resource(string name)
        {
            using(var stream=typeof(Files).Assembly.GetManifestResourceStream("Vovania."+name))
            {
                if(stream==null) throw new InvalidDataException("Missing embedded resource "+name);
                return Read(stream,Limit);
            }
        }
        internal static byte[] Read(Stream source, int max)
        {
            if(source.CanSeek && source.Length>max) throw new InvalidDataException("The file is too large.");
            using(var buf=new MemoryStream())
            {
                byte[] chunk=new byte[32768];
                for(int n;(n=source.Read(chunk,0,chunk.Length))>0;)
                {
                    if(buf.Length+n>max) throw new InvalidDataException("The file exceeds the size limit.");
                    buf.Write(chunk,0,n);
                }
                return buf.ToArray();
            }
        }
        internal static byte[] Read(string path,int max=Limit)
        {
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                return Read(stream,max);
        }
        internal static string Clip(string text,int max)
        {
            text=text??"";
            if(text.Length<=max)return text;
            int n=char.IsHighSurrogate(text[max-1])?max-1:max;
            return text.Substring(0,n);
        }
        internal static bool IsFile(string path,bool allowCloud=false)
        {
            if(!File.Exists(path))return false;
            var flags=File.GetAttributes(path);
            return (flags&FileAttributes.Directory)==0&&DocumentEntry.Safe(path,flags,allowCloud);
        }
        internal static void Atomic(string path,byte[] content,string backup=null,bool allowCloud=false,
            bool? replaceExisting=null,Action beforeCommit=null)
        {
            var dir=Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(dir);
            if(!DocumentEntry.Safe(dir,File.GetAttributes(dir),allowCloud))
                throw new IOException("Choose a supported destination folder.");
            if(File.Exists(path) && !IsFile(path,allowCloud))throw new IOException("A link cannot be replaced.");
            if(backup!=null && File.Exists(backup) && !IsFile(backup,allowCloud))throw new IOException("Check the backup file.");
            string temp=Path.Combine(dir,".D200H-"+Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                using(var fs=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {fs.Write(content,0,content.Length);fs.Flush(true);}
                beforeCommit?.Invoke();
                if(replaceExisting??File.Exists(path))File.Replace(temp,path,backup,true);
                else File.Move(temp,path);
            }
            finally{try{if(File.Exists(temp))File.Delete(temp);}catch(IOException){}}
        }
        internal static string Save(Layout doc,string path=null,Action<Layout> validate=null,string expectedTarget=null,string expectedBackup=null)
        {
            var data=doc.Bytes();
            if(path!=null)Profiles.Export(path,data,Legacy);
            else Profiles.Plan(data,expectedBackup==null?null:Previous,validate,expectedTarget,expectedBackup).Apply(()=>{});
            return Hash(data);
        }
        internal static string StableId(string text)
        {
            using(var h=SHA256.Create())
            {
                var value=h.ComputeHash(Encoding.UTF8.GetBytes(text.ToLowerInvariant()));
                return Convert.ToBase64String(value,0,12).Replace('+','-').Replace('/','_');
            }
        }
    }

    [DataContract]
    internal sealed class Layout
    {
        [DataMember(Name="format",Order=0)] public int Format=1;
        [DataMember(Name="home",Order=1)] public string Home=null;
        [DataMember(Name="brightness",Order=2)] public int Brightness=75;
        [DataMember(Name="pages",Order=3)] public List<Sheet> Pages=new List<Sheet>();
        [DataMember(Name="publishInputs",Order=7,EmitDefaultValue=false)] public bool PublishInputs=false;
        [DataMember(Name="namesMigrated",Order=8,EmitDefaultValue=false)] public bool NamesMigrated=true;
        [DataMember(Name="racingKeysMigrated",Order=9,EmitDefaultValue=false)] public bool RacingKeysMigrated=true;
        [DataMember(Name="fastTapsMigrated",Order=10,EmitDefaultValue=false)] public bool FastTapsMigrated=true;
        internal Sheet Find(string id)=>Pages.FirstOrDefault(p=>p.Id==id);
        internal static Layout Preset()=>Read(Files.Resource("Vovania.json"));
        internal static Layout Open(string path)=>Read(Files.Read(path));
        internal static Layout LoadChecked(string path,Action<Layout> validate,out string revision)
        {
            var bytes=Files.Read(path);
            var doc=Read(bytes);
            validate(doc);
            revision=Files.Hash(bytes);
            return doc;
        }
        internal static Layout Read(byte[] data)
        {
            if(data==null || data.Length<2 || data.Length>Files.Limit)throw new InvalidDataException("Check the layout file size.");
            using(var stream=new MemoryStream(data,false))
            {
                var doc=(Layout)new DataContractJsonSerializer(typeof(Layout)).ReadObject(stream);
                if(doc==null)throw new InvalidDataException("Could not read the layout.");
                // DataContract leaves this flag false for pre-1.2.1 files.
                if(!doc.NamesMigrated)doc.MigrateNames();
                doc.Normalize();
                if(!doc.RacingKeysMigrated)doc.UpgradeRacingKeys();
                if(!doc.FastTapsMigrated)doc.UpgradeFastTaps();
                return doc;
            }
        }
        internal byte[] Bytes()
        {
            Normalize();
            using(var stream=new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(Layout)).WriteObject(stream,this);
                if(stream.Length>Files.Limit)throw new InvalidDataException("The layout exceeds 64 MB.");
                return stream.ToArray();
            }
        }
        internal Layout Copy()=>Read(Bytes());
        internal int Used=>Pages.Sum(p=>p.Keys.Count(k=>k.Steps.Count>0));
        internal int Icons=>Pages.Sum(p=>p.Keys.Count(k=>!String.IsNullOrEmpty(k.Icon)));
        internal int Hotkeys=>Pages.SelectMany(p=>p.Keys).SelectMany(k=>k.Steps).Count(s=>s.Kind=="keys");
        // Earlier Vovania profiles did not expose the wide display as a
        // navigation key. Only add the missing route on the original pages.
        // An explicitly empty target is the user's choice to disable it.
        void UpgradeWideNavigation()
        {
            var home=Find("9NGutX_tJGkwURnK");
            var stats=Find("R_QUB0T54bh9Lrn_");
            var gears=Find("uJZ3soT9s6jN9Jd4");
            if(home?.Profile!="Vovania"||stats?.Profile!="Vovania"||gears?.Profile!="Vovania")return;
            if(home.WidePage==null)home.WidePage=stats.Id;
            if(stats.WidePage==null)stats.WidePage=home.Id;
            if(gears.WidePage==null)gears.WidePage=home.Id;
        }
        // Apply the original 1.2.6 upgrade first. It recognizes the exit
        // shortcut by its original artwork, assignment and lack of a timer.
        static readonly Lazy<KeyDef[]> originalKeys=new Lazy<KeyDef[]>(()=>{
            var preset=Preset();
            return preset.Find("9NGutX_tJGkwURnK").Keys;
        });
        internal void UpgradeRacingKeys()
        {
            RacingKeysMigrated=true;
            var page=Find("9NGutX_tJGkwURnK");
            if(Format>=3||page?.Profile!="Vovania")return;
            foreach(int slot in new[]{4,12}){
                var key=page.Keys[slot];
                if(key.Confirm||key.Missing||key.Steps.Count!=1||!string.IsNullOrEmpty(key.Label))continue;
                var op=key.Steps[0];
                if(op.Kind!="keys"||op.PressMs!=0||op.HoldWhilePressed||op.Optional||
                    !string.IsNullOrEmpty(op.Badge)||!string.IsNullOrEmpty(op.Args))continue;
                var original=originalKeys.Value[slot];
                if(key.Icon!=original.Icon||op.Value!=original.Steps[0].Value)continue;
                op.HoldWhilePressed=original.Steps[0].HoldWhilePressed;
                op.PressMs=original.Steps[0].PressMs;
                Format=3;
            }
        }

        // Upgrade single taps on the three Vovania pages once. Preserve the
        // exit button, holds and macro steps. Saving records the migration so
        // a later duration selected in the editor survives the next load.
        internal void UpgradeFastTaps()
        {
            FastTapsMigrated=true;
            foreach(var page in Pages){
                if(page.Profile!="Vovania"||(page.Id!="9NGutX_tJGkwURnK"&&
                    page.Id!="R_QUB0T54bh9Lrn_"&&page.Id!=Gearbox.PageId))continue;
                for(int i=0;i<page.Keys.Length;i++){
                    if(page.Id=="9NGutX_tJGkwURnK"&&i==4)continue;
                    var key=page.Keys[i];
                    if(key.Steps.Count!=1)continue;
                    var op=key.Steps[0];
                    if(op.Kind!="keys"||op.LongPress||!KeyTiming.Valid(op.PulseMs))continue;
                    op.PressMs=KeyTiming.Fast;
                    Format=3;
                }
            }
        }

        internal void MigrateNames()
        {
            if(Pages==null)return;
            foreach(var p in Pages){
                if(p?.Profile!="Vovania")continue;
                switch(p.Id){
                    case "9NGutX_tJGkwURnK": if(p.Name=="Страница 1")p.Name="Page 1"; break;
                    case "R_QUB0T54bh9Lrn_": if(p.Name=="Страница 2")p.Name="Page 2"; break;
                    case "uJZ3soT9s6jN9Jd4": if(p.Name=="Страница 3")p.Name="Page 3"; break;
                }
            }
            NamesMigrated=true;
        }
        internal void Normalize()
        {
            if((Format<1 || Format>3) || Pages==null || Pages.Count<1 || Pages.Count>120 || Brightness<1 || Brightness>100)
                throw new InvalidDataException("Use a D200H layout with 1–120 pages and brightness of 1–100%.");
            var ids=new HashSet<string>();
            long art=0;
            foreach(var p in Pages)
            {
                if(p==null || string.IsNullOrWhiteSpace(p.Id) || !ids.Add(p.Id) || p.Id.Length>128 || p.Keys==null || p.Keys.Length!=13)throw new InvalidDataException("Check page names, identifiers and button counts.");
                p.Profile=Files.Clip(p.Profile,100);
                p.Name=String.IsNullOrWhiteSpace(p.Name)?"Page "+ids.Count:Files.Clip(p.Name,100);
                if(p.Mini!="stats")p.Mini="clock";
                foreach(var k in p.Keys)
                {
                    if(k==null)throw new InvalidDataException("A button definition is missing.");
                    k.Label=Files.Clip(k.Label,128);
                    if(k.Steps==null)k.Steps=new List<Op>();
                    if(k.Confirm&&k.Steps.Count==0)k.Confirm=false;
                    if(k.Confirm&&k.Steps.Any(op=>op?.Kind=="hold"))
                        throw new InvalidDataException("A held SimHub input cannot also require a release to run.");
                    if(k.Steps.Count>80)throw new InvalidDataException("A macro can have up to 80 steps.");
                    art+=CheckIcon(k.Icon,p,k);
                    foreach(var s in k.Steps)
                    {
                        if(s==null || String.IsNullOrEmpty(s.Kind) || s.Kind.Length>64)throw new InvalidDataException("An action type is missing.");
                        s.Value=s.Value??"";s.Args=s.Args??"";
                        if(s.HoldWhilePressed&&(s.Kind!="keys"||s.PressMs!=0||k.Confirm||k.Steps.Count!=1))
                            throw new InvalidDataException("Hold while pressed needs one keyboard shortcut, without a timer or release confirmation.");
                        if(s.Kind=="keys"&&(s.HoldWhilePressed||s.PulseMs<30||s.TimedHold))Format=3;
                        if(s.SuggestedExe!=null&&(s.Kind!="app"||!Commands.ValidProgramName(s.SuggestedExe)))
                            throw new InvalidDataException("A suggested application must be an EXE filename without a path.");
                        if(s.Value.Length>32760 || s.Args.Length>32760 || (s.Value+s.Args).Contains("\0"))
                            throw new InvalidDataException("A command exceeds the length limit or contains an invalid character.");
                        art+=CheckIcon(s.Badge,p,k);
                    }
                }
                if(art>Files.Limit)throw new InvalidDataException("The images exceed the total size limit.");
            }
            if(!ids.Contains(Home))throw new InvalidDataException("The home page is missing.");
            UpgradeWideNavigation();
            var linked=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var p in Pages){
                if(!string.IsNullOrEmpty(p.WidePage) && (!ids.Contains(p.WidePage)||p.WidePage==p.Id))
                    throw new InvalidDataException("Choose a different destination for the wide display on ‘"+p.Name+"’.");
                if(!string.IsNullOrEmpty(p.OnlyIn) && !Commands.ValidProgramName(p.OnlyIn))
                    throw new InvalidDataException("Choose an EXE for the shortcut restriction on ‘"+p.Name+"’.");
                if(!string.IsNullOrEmpty(p.ActivateFor) && (!Commands.ValidProgramName(p.ActivateFor)||!linked.Add(p.ActivateFor)))
                    throw new InvalidDataException("Choose a unique foreground app for ‘"+p.Name+"’.");
                // Older releases must not silently ignore app restrictions
                // or reinterpret held actions on a safety-sensitive profile.
                if(!string.IsNullOrEmpty(p.OnlyIn)||!string.IsNullOrEmpty(p.ActivateFor)||p.Keys.Any(k=>k.Confirm)||
                    p.Keys.SelectMany(k=>k.Steps).Any(op=>op.Kind=="hold"||op.Kind=="ab9"||op.PressMs!=0||op.Optional))Format=Math.Max(Format,2);
            }
        }
        static int CheckIcon(string data,Sheet page,KeyDef key)
        {
            if(String.IsNullOrEmpty(data))return 0;
            try{return IconLength(data);}
            catch(Exception e)when(e is InvalidDataException||e is FormatException){
                throw new InvalidDataException(page.Name+" · Button "+(Array.IndexOf(page.Keys,key)+1)+" · "+e.Message,e);
            }
        }
        static int IconLength(string data)
        {
            if(data.Length>262144)throw new InvalidDataException("The icon is too large.");
            byte[] b=Convert.FromBase64String(data);
            if(!GraphicsData.IsPanelPNG(b))throw new InvalidDataException("Use a 196 × 196 PNG icon.");
            return data.Length;
        }
    }

    [DataContract]
    internal sealed class Sheet
    {
        [DataMember(Name="id",Order=0)] public string Id=Guid.NewGuid().ToString("N");
        [DataMember(Name="name",Order=1)] public string Name;
        [DataMember(Name="profile",Order=2)] public string Profile;
        [DataMember(Name="mini",Order=3)] public string Mini="clock";
        [DataMember(Name="keys",Order=4)] public KeyDef[] Keys=Enumerable.Range(0,13).Select(_=>new KeyDef()).ToArray();
        [DataMember(Name="widePage",Order=5,EmitDefaultValue=false)] public string WidePage;
        [DataMember(Name="onlyIn",Order=6,EmitDefaultValue=false)] public string OnlyIn;
        [DataMember(Name="activateFor",Order=7,EmitDefaultValue=false)] public string ActivateFor=null;
        internal Sheet Duplicate(string name)
        {
            var other=new Sheet{Name=name,Profile=Profile,Mini=Mini,WidePage=WidePage,OnlyIn=OnlyIn};
            for(int i=0;i<Keys.Length;i++){
                other.Keys[i]=Keys[i].Copy();
                foreach(var op in other.Keys[i].Steps)if((op.Kind=="page" || op.Kind=="once") && op.Value==Id)op.Value=other.Id;
            }
            return other;
        }
        public override string ToString()=>Name;
    }

    [DataContract]
    internal sealed class KeyDef
    {
        [DataMember(Name="label",Order=0,EmitDefaultValue=false)] public string Label="";
        [DataMember(Name="icon",Order=1,EmitDefaultValue=false)] public string Icon;
        [DataMember(Name="missing",Order=2,EmitDefaultValue=false)] public bool Missing;
        [DataMember(Name="steps",Order=3,EmitDefaultValue=false)] public List<Op> Steps=new List<Op>();
        [DataMember(Name="confirm",Order=4,EmitDefaultValue=false)] public bool Confirm=false;
        internal bool Empty=>string.IsNullOrWhiteSpace(Label) && string.IsNullOrEmpty(Icon) && Steps.Count==0;
        internal KeyDef Copy()=>new KeyDef{Label=Label,Icon=Icon,Missing=Missing,Confirm=Confirm,Steps=Steps.Select(x=>x.Copy()).ToList()};
        internal const int CaptionLimit=64;
        internal string PanelCaption=>Files.Clip(Caption,CaptionLimit);
        internal string Caption
        {
            get {
                if(!string.IsNullOrWhiteSpace(Label)||!string.IsNullOrEmpty(Icon)||Steps.Count==0)return Label??"";
                if(Steps.Count>1)return "Macro";
                var s=Steps[0];
                switch(s.Kind){
                    case "keys":case "input":case "hold":return s.Value;
                    case "app":return s.ShortName;
                    case "hub":return "SimHub";
                    case "ab9":return Gearbox.Find(s.Value)?.Label??"AB9";
                    case "back":return "Back";
                    case "page":case "once":return "Page";
                    case "url":return "Link";
                    case "wait":return "Delay";
                    default:return "?";
                }
            }
        }
    }

    [DataContract]
    internal sealed class Op
    {
        [DataMember(Name="kind",Order=0)] public string Kind=null;
        [DataMember(Name="value",Order=1,EmitDefaultValue=false)] public string Value="";
        [DataMember(Name="args",Order=2,EmitDefaultValue=false)] public string Args="";
        [DataMember(Name="badge",Order=3,EmitDefaultValue=false)] public string Badge=null;
        [DataMember(Name="pressMs",Order=4,EmitDefaultValue=false)] public int PressMs=0;
        [DataMember(Name="skipMissing",Order=5,EmitDefaultValue=false)] public bool Optional=false;
        [DataMember(Name="suggestedExe",Order=6,EmitDefaultValue=false)] public string SuggestedExe=null;
        [DataMember(Name="holdWhilePressed",Order=7,EmitDefaultValue=false)] public bool HoldWhilePressed=false;
        // Missing durations in existing macros and unrelated profiles retain
        // their original meaning. New keyboard actions store the duration.
        internal int PulseMs=>HoldWhilePressed?0:PressMs==0?70:PressMs;
        internal bool TimedHold=>Kind=="keys"&&PulseMs>KeyTiming.TapMax;
        internal bool LongPress=>HoldWhilePressed||TimedHold;
        internal string Timing=>HoldWhilePressed?"Hold while pressed":
            TimedHold?"Timed hold · "+PulseMs+" ms":PulseMs+" ms";
        internal Op Copy()=>(Op)MemberwiseClone();
        internal static string FileName(string value)
        {
            string name=(value??"").Trim().Replace('\\','/');
            return name.Substring(name.LastIndexOf('/')+1);
        }
        // A hint is never an executable path. A manually entered relative
        // filename must still fail validation, even on an optional step.
        internal string ProgramName=>string.IsNullOrEmpty(Value)?SuggestedExe??"":FileName(Value);
        internal bool NeedsLocation=>Kind=="app"&&string.IsNullOrEmpty(Value)&&!IsHub&&Commands.ValidProgramName(SuggestedExe);
        internal string ShortName
        {
            get {var n=ProgramName;int i=n.LastIndexOf('.');return i>0?n.Substring(0,i):n;}
        }
        internal bool IsHub=>Kind=="app" && string.IsNullOrWhiteSpace(Args) &&
            (String.Equals(ProgramName,"SimHubWPF.exe",StringComparison.OrdinalIgnoreCase) || String.Equals(ProgramName,"SimHub.exe",StringComparison.OrdinalIgnoreCase));
        internal string Title(Layout l)
        {
            switch(Kind){
                case "keys":return String.IsNullOrEmpty(Value)?"Keyboard shortcut":
                    LongPress||PulseMs==KeyTiming.Fast?Value+" · "+Timing:Value;
                case "wait":return Value+" ms";
                case "app":return IsHub?"SimHub · already running":NeedsLocation?"Locate "+ProgramName:String.IsNullOrEmpty(Value)?"Choose an app":FileName(Value);
                case "page":case "once":return (Kind=="page"?"→ ":"↪ ")+(l.Find(Value)?.Name??"Choose a page");
                case "back":return "Back";
                case "input":return "SimHub input · "+Value;
                case "hold":return "Hold SimHub input · "+Value;
                case "ab9":return "AZOM · "+(Gearbox.Find(Value)?.Label??"Choose AB9 layout");
                case "hub":return "Action · "+Value;
                case "url":return String.IsNullOrEmpty(Value)?"Link":Value;
                default:return "Replace action · "+Value;
            }
        }
    }

    internal static class GraphicsData
    {
        // WIC may stop decoding after the visible rows. Validate framing,
        // including the end marker and checksums, before using that image.
        internal static bool CompletePNG(byte[] bytes)
        {
            if(!IsPanelPNG(bytes))return false;
            uint Read(int i)=>(uint)bytes[i]<<24|(uint)bytes[i+1]<<16|(uint)bytes[i+2]<<8|bytes[i+3];
            bool data=false;
            for(int pos=8;pos<=bytes.Length-12;){
                uint n=Read(pos);
                if(n>bytes.Length-pos-12||pos==8&&n!=13)return false;
                int size=(int)n;
                if(ArtworkPacket.CRC(bytes,pos+4,size+4)!=Read(pos+size+8))return false;
                uint kind=Read(pos+4);
                if(kind==0x49444154&&size>0)data=true; // IDAT
                if(kind==0x49454E44)return data&&size==0&&pos+12==bytes.Length; // IEND
                pos+=12+size;
            }
            return false;
        }
        internal static bool IsPanelPNG(byte[] bytes)
        {
            return bytes!=null && bytes.Length>32 && bytes.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})
                && bytes[12]=='I' && bytes[13]=='H' && bytes[14]=='D' && bytes[15]=='R'
                && bytes[16]==0 && bytes[17]==0 && bytes[18]==0 && bytes[19]==196
                && bytes[20]==0 && bytes[21]==0 && bytes[22]==0 && bytes[23]==196;
        }
    }
}
