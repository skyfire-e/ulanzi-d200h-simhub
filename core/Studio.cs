using System;
using System.IO;
using System.Collections.Generic;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Vovania.Deck
{
    // JsonReaderWriterFactory turns the archive into inert nodes. No user
    // controlled type names are resolved. Nothing is extracted to disk.
    internal static class Fields
    {
        internal static string NameOf(XElement e)=>(string)e.Attribute("item")??e.Name.LocalName;
        internal static XElement Get(this XElement e,string name)=>e?.Elements().FirstOrDefault(n=>String.Equals(NameOf(n),name,StringComparison.OrdinalIgnoreCase));
        internal static string Text(this XElement e,params string[] names)
        {
            foreach(var name in names){var child=e.Get(name);if(child!=null && !child.HasElements && !string.IsNullOrWhiteSpace(child.Value))return child.Value.Trim();}
            return "";
        }
        internal static int Number(this XElement e,string name,int fallback=0){int n;return Int32.TryParse(e.Text(name),out n)?n:fallback;}
        internal static XElement Read(byte[] data)
        {
            if(data.Length>4*1024*1024)throw new InvalidDataException("manifest.json is too large.");
            var q=new XmlDictionaryReaderQuotas{MaxDepth=42,MaxArrayLength=1024*1024,MaxStringContentLength=1024*1024,MaxNameTableCharCount=1<<20,MaxBytesPerRead=65536};
            int start=data.Length>=3 && data[0]==239 && data[1]==187 && data[2]==191?3:0;
            using(var reader=JsonReaderWriterFactory.CreateJsonReader(data,start,data.Length-start,Encoding.UTF8,q,null))
                return XElement.Load(reader);
        }
    }

    internal sealed class StudioSource : IDisposable
    {
        private readonly Dictionary<string,Func<byte[]>> files=new Dictionary<string,Func<byte[]>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<IDisposable> opened=new List<IDisposable>();
        private long bytes;
        private int entries;
        internal IEnumerable<string> Names=>files.Keys;
        internal static string Clean(string raw)
        {
            string path=(raw??"").Replace('\\','/');
            if(path.StartsWith("./",StringComparison.Ordinal))path=path.Substring(2);
            if(path.Length==0 || path.Length>2048 || path.IndexOfAny(new[]{':','\0'})>=0 || path.Split('/').Any(s=>s.Length==0||s=="."||s==".."))return "";
            return path;
        }
        private void Add(string name,Func<byte[]> read)
        {
            if(++entries>20000)throw new InvalidDataException("The profile has too many files.");
            name=Clean(name);
            if(name.Length==0||files.ContainsKey(name))throw new InvalidDataException("The profile has an unexpected or duplicate path.");
            files.Add(name,read);
        }
        internal byte[] Get(string key)
        {
            Func<byte[]> read;
            if(!files.TryGetValue(Clean(key),out read))return null;
            var data=read();
            bytes+=data.Length;
            if(bytes>256L*1024*1024)throw new InvalidDataException("The extracted data exceeds the size limit.");
            return data;
        }
        internal void Archive(string name)
        {
            byte[] data=Files.Read(name,Files.ArchiveLimit);
            int start=0;
            foreach(string header in new[]{"#Version: 2\r\n","#Version: 2\n"}){
                if(data.Take(header.Length).SequenceEqual(Encoding.ASCII.GetBytes(header))){start=header.Length;break;}
            }
            if(data.Length<start+4 || data[start]!=80 || data[start+1]!=75)throw new InvalidDataException("Choose a version 2 .ulanziDeckProfile export or a ZIP file.");
            var ms=new MemoryStream(data,start,data.Length-start,false);
            opened.Add(ms);
            var zip=new ZipArchive(ms,ZipArchiveMode.Read,false,Encoding.UTF8);
            opened.Add(zip);
            if(zip.Entries.Count>20000)throw new InvalidDataException("The archive has too many entries.");
            foreach(var m in zip.Entries)
            {
                string key=m.FullName.Replace('\\','/');
                if(key.EndsWith("/",StringComparison.Ordinal)||key.StartsWith("__MACOSX/"))continue;
                var entry=m;
                Add(key,()=>{
                    if(entry.Length>Files.PictureLimit)throw new InvalidDataException("A file in the profile exceeds the size limit.");
                    using(var s=entry.Open())return Files.Read(s,Files.PictureLimit);
                });
            }
        }
        internal void Local(string root)
        {
            var dir=new DirectoryInfo(root);
            if(!dir.Exists || !dir.Name.EndsWith(".ulanziProfile",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Choose a .ulanziProfile folder.");
            var flags=dir.Attributes;
            string prefix=dir.Name;
            if((flags&FileAttributes.ReparsePoint)!=0){
                if(!DocumentEntry.Junction(dir.FullName,flags))
                    throw new InvalidDataException("Select a .ulanziProfile directory or a junction to one.");
                // Studio page IDs include the profile directory's original UUID.
                string actual=Path.GetFileName(DocumentEntry.FinalDirectory(dir.FullName));
                if(actual.EndsWith(".ulanziProfile",StringComparison.OrdinalIgnoreCase))prefix=actual;
            }
            Walk(dir,prefix,0);
        }
        void Walk(DirectoryInfo dir,string prefix,int depth)
        {
            if(depth>10||(depth>0&&(dir.Attributes&FileAttributes.ReparsePoint)!=0))return;
            foreach(var child in dir.EnumerateFileSystemInfos())
            {
                if((child.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                var name=prefix+"/"+child.Name;
                if(child is DirectoryInfo)Walk((DirectoryInfo)child,name,depth+1);
                else if(child.Name.Equals("manifest.json",StringComparison.OrdinalIgnoreCase)||Studio.ImageFile(child.Name))
                {
                    var path=child.FullName;
                    Add(name,()=>Files.Read(path,Files.PictureLimit));
                }
            }
        }
        public void Dispose()
        {
            for(int i=opened.Count-1;i>=0;i--)opened[i].Dispose();
            opened.Clear();
        }
    }

    internal sealed class Studio
    {
        internal static readonly string[] ImageTypes={".png",".jpg",".jpeg",".bmp",".gif",".ico",".tif",".tiff"};
        internal static bool ImageFile(string file)=>ImageTypes.Any(x=>file.EndsWith(x,StringComparison.OrdinalIgnoreCase));
        static void ScanVendor(string path,int depth,HashSet<string> candidates,ref int budget)
        {
            if(depth>4||budget--<=0)return;
            try{
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return;
                string part=Path.GetFileName(path).ToLowerInvariant();
                if(part=="profilesv2"){candidates.Add(path);return;}
                switch(part){
                    case "cache":case "logs":case "icons":case "plugins":case "images":case "system":case "node_modules":return;
                }
                foreach(string child in Directory.EnumerateDirectories(path).Take(100)){
                    if(budget<=0)break;
                    ScanVendor(child,depth+1,candidates,ref budget);
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal static IEnumerable<string> Folders()=>Folders(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),Files.Local);
        internal static IEnumerable<string> Folders(params string[] dataRoots)
        {
            var entries=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string appdata in dataRoots){
                if(string.IsNullOrWhiteSpace(appdata) || !Directory.Exists(appdata))continue;
                var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(string variant in new[]{@"Ulanzi\UlanziDeck",@"Ulanzi\UlanziStudio",@"Ulanzi\Ulanzi Studio","UlanziDeck","UlanziStudio","Ulanzi Studio"}){
                    known.Add(Path.Combine(appdata,variant,"ProfilesV2"));
                }
                var candidates=new HashSet<string>(known,StringComparer.OrdinalIgnoreCase);
                // Versioned vendor data directories also occur. Bound the
                // scan to Ulanzi folders, never the whole user directory.
                int budget=240;
                try{
                    foreach(var dir in Directory.EnumerateDirectories(appdata,"*Ulanzi*").Take(24))
                        ScanVendor(dir,0,candidates,ref budget);
                }catch(IOException){}catch(UnauthorizedAccessException){}
                foreach(string folder in candidates){
                    try{
                        if(!Directory.Exists(folder))continue;
                        bool blocked=false,knownPath=known.Contains(folder);
                        // Only the explicit vendor paths may cross a junction on
                        // the way to ProfilesV2. The broader scan does not follow links.
                        for(var d=new DirectoryInfo(folder);d!=null&&!string.Equals(d.FullName,appdata,StringComparison.OrdinalIgnoreCase);d=d.Parent){
                            var flags=d.Attributes;
                            if((flags&FileAttributes.ReparsePoint)!=0&&(!knownPath||!DocumentEntry.Junction(d.FullName,flags))){
                                blocked=true;break;
                            }
                        }
                        if(blocked)continue;
                        foreach(var p in Directory.EnumerateDirectories(folder,"*.ulanziProfile").Take(120)){
                            var flags=File.GetAttributes(p);
                            if((flags&FileAttributes.ReparsePoint)==0||DocumentEntry.Junction(p,flags))entries.Add(p);
                        }
                    }catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
            return UniqueFolders(entries,DocumentEntry.DirectoryIdentity);
        }
        internal static IEnumerable<string> UniqueFolders(IEnumerable<string> paths,Func<string,string> identity)
        {
            // Keep a stable, browsable path. Equal display names or identical
            // manifests are not proof that two folders are the same profile.
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string path in paths.OrderBy(p=>p,StringComparer.OrdinalIgnoreCase)){
                string key=null;
                try{key=identity(path);}
                catch(IOException){}catch(UnauthorizedAccessException){}
                if(string.IsNullOrEmpty(key)||seen.Add(key))yield return path;
            }
        }
        internal static IEnumerable<KeyValuePair<string,string>> Profiles()
        {
            foreach(string path in Folders()){
                string name;
                try{name=DisplayName(path);}
                catch(Exception){continue;}
                if(name!=null)yield return new KeyValuePair<string,string>(name==""?"Ulanzi D200H":name,path);
            }
        }
        internal static IEnumerable<KeyValuePair<string,string>> MenuLabels(IEnumerable<KeyValuePair<string,string>> profiles)
        {
            // A name or the start of a UUID is not a unique identifier.
            // Show a path only when the visible titles would be identical.
            var items=profiles.Select(p=>new{Label="Studio · "+Files.Clip(p.Key,48),Path=p.Value}).ToList();
            var counts=items.ToLookup(p=>p.Label,StringComparer.OrdinalIgnoreCase);
            foreach(var item in items){
                string label=item.Label;
                if(counts[label].Count()>1)label+="\r\n"+item.Path;
                yield return new KeyValuePair<string,string>(label,item.Path);
            }
        }
        internal static string DisplayName(string dir)
        {
            string path=Path.Combine(dir,"manifest.json");
            if(!Files.IsFile(path))return null;
            var root=Fields.Read(Files.Read(path,4194304));
            if(!IsModel(root))return null;
            return root.Text("Name");
        }
        static bool IsModel(XElement root)
        {
            string model=root.Get("Device").Text("Model").ToUpperInvariant().Replace(" ","");
            return model=="D200H"||model=="ULANZID200H"||model.Length==0;
        }
        private readonly Func<byte[],string> convert;
        private readonly Dictionary<string,string> cache=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string,string> lookup=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Lazy<Dictionary<string,string>> known=new Lazy<Dictionary<string,string>>(KnownArt);
        private StudioSource src;
        private string folder,sourceId;
        private List<string> top,all;
        private static Dictionary<string,string> KnownArt()
        {
            var preset=Layout.Preset();
            var dict=new Dictionary<string,string>();
            foreach(string row in Encoding.UTF8.GetString(Files.Resource("known.tsv")).Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cells=row.Trim().Split('\t');
                var k=preset.Pages[int.Parse(cells[1])].Keys[int.Parse(cells[2])];
                int n=int.Parse(cells[3]);dict[cells[0]]=n<0?k.Icon:k.Steps[n].Badge;
            }
            return dict;
        }
        internal Studio(Func<byte[],string> encoder){convert=encoder;}
        internal Layout Import(string path)
        {
            if(path.EndsWith(".json",StringComparison.OrdinalIgnoreCase) && File.Exists(path)){
                return Layout.Open(path);
            }
            using(src=new StudioSource())
            {
                lookup.Clear();cache.Clear();
                if(Directory.Exists(path))src.Local(path);else src.Archive(path);
                var roots=src.Names.Where(n=>n.EndsWith(".ulanziprofile/manifest.json",StringComparison.OrdinalIgnoreCase)).ToList();
                if(roots.Count!=1)throw new InvalidDataException("Choose a single version 2 D200H profile.");
                folder=roots[0].Substring(0,roots[0].LastIndexOf('/'));
                sourceId=Op.FileName(folder);
                sourceId=sourceId.Substring(0,sourceId.Length-".ulanziProfile".Length);
                var root=Fields.Read(src.Get(roots[0]));
                if(!IsModel(root))throw new InvalidDataException("The profile is for a different panel model.");
                string profile=root.Text("Name");
                if(profile=="")profile="Ulanzi D200H";
                string prefix=folder+"/Profiles/";
                var available=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var file in src.Names){
                    if(!file.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))continue;
                    var parts=file.Substring(prefix.Length).Split('/');
                    if(parts.Length==2&&parts[1].Equals("manifest.json",StringComparison.OrdinalIgnoreCase))available.Add(parts[0]);
                    if(ImageFile(file)){
                        // The same filename may represent unrelated buttons on
                        // different pages. A basename fallback is page-local.
                        string name=parts[0]+"/"+Op.FileName(file);
                        lookup[name]=lookup.ContainsKey(name)?"":file;
                    }
                }
                if(available.Count==0 || available.Count>120)throw new InvalidDataException("A profile must have 1–120 pages.");
                var ordered=root.Get("Pages");
                string home=ordered.Text("Current");
                if(home!=""&&!available.Contains(home))
                    throw new InvalidDataException("The selected home page is missing. Export the complete Studio profile again.");
                top=new List<string>();
                // Numeric page.goto indexes refer to the original slots. A
                // missing manifest must not move any later destination up.
                foreach(var p in ordered.Get("Pages")?.Elements()??Enumerable.Empty<XElement>()){
                    if(top.Count>=120)throw new InvalidDataException("A profile can list up to 120 pages.");
                    top.Add(available.Contains(p.Value)?p.Value:null);
                }
                all=top.Where(id=>id!=null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                available.ExceptWith(all);
                all.AddRange(available.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase));
                if(top.Count==0)top.Add(all[0]);
                var layout=new Layout();
                long cost=0;
                foreach(var id in all){
                    XElement raw=Fields.Read(src.Get(prefix+id+"/manifest.json"));
                    var pad=raw.Get("Controllers")?.Elements().FirstOrDefault(x=>x.Text("Type").Equals("Keypad",StringComparison.OrdinalIgnoreCase));
                    if(pad==null)throw new InvalidDataException("The page is missing its Keypad section.");
                    var keys=pad.Get("Actions");
                    var sheet=new Sheet{Id=Id(id),Name=raw.Text("Name"),Profile=profile};
                    if(sheet.Name=="")sheet.Name="Page "+(layout.Pages.Count+1);
                    sheet.Mini=keys.Get("3_2").Get("ActionParam").Text("SmallViewMode")=="0"?"stats":"clock";
                    for(int i=0;i<13;i++)
                    {
                        var rawKey=keys.Get((i%5)+"_"+(i/5));if(rawKey==null)continue;
                        var k=sheet.Keys[i];
                        k.Label=View(rawKey).Text("Text");
                        k.Icon=Icon(id,rawKey,out k.Missing);
                        if(rawKey.Text("Action").Length>0)k.Steps=Parse(rawKey,id,0);
                        cost+=(k.Icon?.Length??0)+k.Steps.Sum(x=>x.Badge?.Length??0);
                        if(cost>Files.Limit-1024*1024)throw new InvalidDataException("The icons exceed the total size limit.");
                    }
                    layout.Pages.Add(sheet);
                }
                layout.Home=Id(home==""?all[0]:home);
                layout.MigrateNames();
                layout.Normalize();
                layout.UpgradeRacingKeys();
                layout.UpgradeFastTaps();
                return layout;
            }
        }
        string Id(string key)=>Files.StableId(sourceId+"/"+key);
        static XElement View(XElement key)
        {
            var view=key.Get("ViewParam");
            if(view==null || (string)view.Attribute("type")!="array")return view;
            var arr=view.Elements().ToList();
            int state=key.Number("State");
            return state>=0&&state<arr.Count?arr[state]:arr.FirstOrDefault();
        }
        string Icon(string id,XElement key,out bool missing)
        {
            var view=View(key);
            var refs=new[]{view.Text("IconRel"),view.Text("Icon"),view.Text("IconEx"),view.Text("IconDef"),key.Get("ActionParam").Text("Icon")};
            missing=false;
            foreach(var item in refs.Where(x=>!String.IsNullOrWhiteSpace(x)))
            {
                missing=true;
                var name=Op.FileName(item);
                string rel=StudioSource.Clean(item);
                string local=folder+"/Profiles/"+id+"/";
                string unique;lookup.TryGetValue(id+"/"+name,out unique);
                foreach(var path in new[]{rel!=""?local+rel:"",rel!=""?folder+"/"+rel:"",local+"Images/"+name,unique})
                {
                    if(string.IsNullOrEmpty(path)||!ImageFile(path))continue;
                    if(!cache.TryGetValue(path,out string result))
                    {
                        byte[] bytes=src.Get(path);
                        if(bytes==null)continue;
                        if(!known.Value.TryGetValue(Files.Hash(bytes),out result)){
                            try{result=convert(bytes);}catch(InvalidDataException){result=null;}
                        }
                        cache[path]=result;
                    }
                    if(!String.IsNullOrEmpty(result)){missing=false;return result;}
                }
            }
            return null;
        }
        static string Portable(string file)
        {
            string name=file.Replace('\\','/');
            if(name.Length<11 || !name.Substring(1).StartsWith(":/Users/",StringComparison.OrdinalIgnoreCase))return file;
            int suffix=name.IndexOf('/',9);if(suffix<0)return file;
            string tail=name.Substring(suffix+1);
            foreach(string kind in new[]{"AppData/Roaming/","AppData/Local/"}){
                if(tail.StartsWith(kind,StringComparison.OrdinalIgnoreCase))return (kind.Contains("Roaming")?"%APPDATA%/":"%LOCALAPPDATA%/")+tail.Substring(kind.Length);
            }
            return "%USERPROFILE%/"+tail;
        }
        List<Op> Parse(XElement raw,string current,int depth)
        {
            string name=raw.Text("Action").ToLowerInvariant();
            const string vendor="com.ulanzi.ulanzideck.";
            if(name.StartsWith(vendor,StringComparison.Ordinal))name=name.Substring(vendor.Length);
            var p=raw.Get("ActionParam");
            var s=new Op();
            var list=new List<Op>();
            switch(name)
            {
                case "multiactions.routine":
                    if(depth>=5)return Unsupported("Nested macro");
                    foreach(var child in p.Get("Actions")?.Elements()??Enumerable.Empty<XElement>()){
                        var sub=Parse(child,current,depth+1);
                        if(sub.Count==1 && (sub[0].Kind=="app"||sub[0].Kind=="wait")){
                            bool missing;sub[0].Badge=Icon(current,child,out missing);
                        }
                        list.AddRange(sub);if(list.Count>80)return Unsupported("Macro exceeds the step limit");
                    }
                    return list.Count>0?list:Unsupported("Empty macro");
                case "system.hotkey":case "system.multimedia":
                    s.Kind="keys";s.Value=p.Text("Hotkey","HotKey");
                    if(name=="system.multimedia" && (s.Value=="Play"||s.Value=="Pause"))s.Value="PlayPause";
                    break;
                case "system.open":
                    s.Kind="app";
                    string file=p.Text("Path");
                    s.Args=p.Text("Arguments","Args","Argument","Parameters","Params");
                    if(file.StartsWith("\"",StringComparison.Ordinal) && file.IndexOf('"',1)>0){
                        int end=file.IndexOf('"',1);
                        if(s.Args.Length==0)s.Args=file.Substring(end+1).Trim();
                        file=file.Substring(1,end-1);
                    }
                    s.Value=Portable(file);
                    if(s.Args.Length==0 && Commands.UrlOk(s.Value))s.Kind="url";
                    break;
                case "multiactions.delay":s.Kind="wait";s.Value=p.Text("Value","Delay");break;
                case "system.website":s.Kind="url";s.Value=p.Text("URL");break;
                case "page.back":s.Kind="back";break;
                case "page.prev":case "page.next":
                    int n=top.FindIndex(x=>String.Equals(x,current,StringComparison.OrdinalIgnoreCase));
                    if(n<0)return Unsupported("Page navigation");
                    string neighbor=top[(n+(name=="page.prev"?-1:1)+top.Count)%top.Count];
                    if(neighbor==null)return Unsupported("Destination page");
                    s.Kind="page";s.Value=Id(neighbor);break;
                case "page.goto":case "page.folder":case "page.switch":
                    string dst=p.Text("ProfileUUID","PageUUID");
                    s.Kind=name=="page.folder" && string.Equals(p.Text("AutoReturnAfterAction"),"true",StringComparison.OrdinalIgnoreCase)?"once":"page";
                    if(dst!="" && all.Contains(dst,StringComparer.OrdinalIgnoreCase))s.Value=Id(dst);
                    else if(name=="page.goto" && dst=="" && (p==null||!p.HasElements||p.Text("Page")!="")){
                        // The D200H export uses zero-based indexes, with an
                        // empty ActionParam for the red return-to-home arrow.
                        int target=p==null||!p.HasElements?0:p.Number("Page",-1);
                        if(target<0 || target>=top.Count || top[target]==null)return Unsupported("Destination page");
                        s.Value=Id(top[target]);
                    }else return Unsupported("Switch profile");
                    break;
                case "page.indicator":return list;
                default:return Unsupported(name);
            }
            list.Add(s);return list;
        }
        static List<Op> Unsupported(string value)=>new List<Op>{new Op{Kind="unsupported",Value=Files.Clip(value,100)}};
    }
}
