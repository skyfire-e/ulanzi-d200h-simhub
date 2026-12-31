using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.IO.Compression;
using System.Text.Json;

// Inspect metadata and execute only portable code from the locally built
// release images. Do not resolve vendor DLLs, invoke entry points or start UI.
internal static class InspectRelease
{
    static string Hash(byte[] bytes)=>BitConverter.ToString(SHA256.HashData(bytes)).Replace("-","").ToLowerInvariant();
    const BindingFlags Any=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static void Check(bool ok,string s){if(!ok)throw new Exception(s);}
    static Dictionary<string,byte[]> Validate(string path,bool plugin,params string[] files)
    {
        byte[] image=File.ReadAllBytes(path);
        string name=Path.GetFileName(path);
        using(var reader=new PEReader(new MemoryStream(image,false))){
            var headers=reader.PEHeaders;
            var meta=reader.GetMetadataReader();
            var cor=headers.CorHeader;
            Check((cor.Flags&CorFlags.ILOnly)!=0,"IL only");
            Check((cor.Flags&CorFlags.Requires32Bit)==0,"32-bit only");
            Check((cor.Flags&CorFlags.Prefers32Bit)==0,"32-bit preferred");
            if(plugin)Check(headers.IsDll && headers.CoffHeader.Machine==Machine.I386,"AnyCPU");
            else Check(!headers.IsDll && headers.CoffHeader.Machine==Machine.Amd64 && headers.PEHeader.Subsystem==Subsystem.WindowsGui,"Windows GUI x64");
            Check(plugin==(cor.EntryPointTokenOrRelativeVirtualAddress==0),"entrypoint");
            var allowed=new HashSet<string>{"mscorlib","PresentationFramework","PresentationCore","WindowsBase","System.Xaml"};
            if(plugin)allowed.Add("SimHub.Plugins");
            Check(meta.GetAssemblyDefinition().Version==new Version(1,2,7,0),"release number");
            foreach(var r in meta.AssemblyReferences){
                var asm=meta.GetAssemblyReference(r);string n=meta.GetString(asm.Name);
                Check(allowed.Contains(n)||n=="System"||n.StartsWith("System."),"unexpected dependency: "+n);
            }
            if(plugin){
                var t=meta.TypeDefinitions.Select(h=>meta.GetTypeDefinition(h)).Single(x=>meta.GetString(x.Name)=="D200HPlugin");
                var names=t.GetInterfaceImplementations().Select(i=>meta.GetInterfaceImplementation(i).Interface)
                    .Select(i=>meta.GetTypeReference((TypeReferenceHandle)i)).Select(x=>meta.GetString(x.Name)).ToList();
                Check(names.Contains("IPlugin")&&names.Contains("IInputPlugin")&&names.Contains("IWPFSettingsV2"),"interfaces");
                var methods=t.GetMethods().Select(i=>meta.GetString(meta.GetMethodDefinition(i).Name)).ToList();
                Check(new[]{".ctor","Init","End","GetWPFSettingsControl","get_PictureIcon","get_LeftMenuTitle"}.All(x=>methods.Contains(x)),"hooks");
                Console.WriteLine("SimHub types: "+string.Join(" ",names));
            }
            var embedded=new Dictionary<string,byte[]>();
            foreach(var h in meta.ManifestResources){
                var entry=meta.GetManifestResource(h);
                Check(entry.Implementation.IsNil,"unexpected linked resource");
                string id=meta.GetString(entry.Name);
                var content=reader.GetSectionData(cor.ResourcesDirectory.RelativeVirtualAddress+(int)entry.Offset).GetReader();
                int size=content.ReadInt32();
                embedded.Add(id,content.ReadBytes(size));
            }
            Check(files.Length==embedded.Count,"resource count");
            foreach(var f in files)Check(embedded["Vovania."+Path.GetFileName(f)].SequenceEqual(File.ReadAllBytes(f)),"embedded mismatch "+f);
            Console.WriteLine(name+" | "+image.Length+" | "+Hash(image)+" | "+files.Length+" resources verified");
            foreach(var encoding in new[]{Encoding.UTF8,Encoding.Unicode}){
                string decoded=encoding.GetString(image);
                // Studio.Portable has the literal Windows prefix ":/Users/".
                Check(!decoded.Replace(":/Users/","").Contains("/Users/")&&!decoded.Contains("/work/simkit/"),"mac path");
            }
            return embedded;
        }
    }
    static void ModelTest(byte[] bytes,string path)
    {
        // Use the CLR's type-specific loader. No calls to the installer Main,
        // GUI, plugin Init, unmanaged methods, or any SimHub runtime code.
        var asm=Assembly.Load(bytes);
        Func<string,Type> find=n=>asm.GetType("Vovania.Deck."+n,true);
        var layout=find("Layout");var profile=layout.GetMethod("Preset",Any).Invoke(null,null);
        var stringBytes=layout.GetMethod("Bytes",Any);
        byte[] original=(byte[])stringBytes.Invoke(profile,null);
        var deck=layout.GetMethod("Read",Any).Invoke(null,new object[]{original});
        if(asm.GetName().Name=="Vovania.D200H"){
            File.WriteAllBytes("build/Display-layout.json",original);
            var modes=(IEnumerable)find("Gearbox").GetField("Modes",Any).GetValue(null);
            var labels=modes.Cast<object>().Select(m=>(string)m.GetType().GetField("Label",Any).GetValue(m)).ToArray();
            Check(labels.Length==10&&labels.Distinct().Count()==10,"gearbox mappings");
            File.WriteAllText("build/Display-gearbox.json",JsonSerializer.Serialize(labels));
        }
        var icons=layout.GetProperty("Icons",Any).GetValue(deck);
        Check((int)icons==37,"saved/preset");
        if(path!=null){
            var studio=find("Studio");
            var loader=Activator.CreateInstance(studio,Any,null,new object[]{(Func<byte[],string>)(b=>throw new Exception("unknown icon"))},null);
            var real=studio.GetMethod("Import",Any).Invoke(loader,new object[]{path});
            var actual=(byte[])stringBytes.Invoke(real,null);
            Check(original.SequenceEqual(actual),"all serialized actions and icons");
        }
        var packet=find("ArtworkPacket").GetMethod("Build",Any);
        int i=0;
        string previousMode=null;
        foreach(var page in (IEnumerable)layout.GetField("Pages",Any).GetValue(deck)){
            string mode=(string)page.GetType().GetField("Mini",Any).GetValue(page);
            bool clearWide=mode!=previousMode;
            byte[] data=(byte[])packet.Invoke(null,new object[]{page,null,clearWide});
            Check(data.Length<=190000,"USB page fits the panel");
            using(var zip=new ZipArchive(new MemoryStream(data),ZipArchiveMode.Read))
            using(var manifest=zip.GetEntry("manifest.json").Open())
            using(var json=JsonDocument.Parse(manifest)){
                var slots=json.RootElement;
                for(int button=0;button<13;button++){
                    var slot=slots.GetProperty((button%5)+"_"+(button/5));
                    var icon=slot.GetProperty("ViewParam")[0].GetProperty("Icon").GetString();
                    Check(zip.GetEntry(icon)!=null,"USB button has a bundled image");
                }
                Check(slots.TryGetProperty("3_2",out var wide)==clearWide,"wide background follows mode change");
                if(clearWide)Check(wide.GetProperty("SmallViewMode").GetInt32()==2,"wide background mode");
            }
            i++;
            previousMode=mode;
            if(asm.GetName().Name=="Vovania.D200H")
                File.WriteAllBytes("build/Display-"+i+".zip",data);
        }
        if(asm.GetName().Name=="Vovania.D200H"){
            foreach(var name in new[]{"WindowsPanel+NativeOverlappedData","WindowsPanel+InterfaceData","WindowsPanel+Attributes","WindowsActions+NativeInput"}){
                int native=Marshal.SizeOf(find(name));
                int expected=name.EndsWith("Attributes")?12:name.EndsWith("NativeInput")?40:32;
                Check(native==expected,"64-bit layout "+name+" "+native);
            }
        }
        Console.WriteLine(asm.GetName().Name+" · tested embedded portable serializer, page packets and layout. Optional archive compared = "+(path!=null));
    }
    static void Main(string[] args)
    {
        var art=new[]{"assets/Vovania.json","assets/known.tsv","assets/Logo.png"};
        var files=new[]{"build/Vovania.D200H.dll"};
        var top=Validate("build/D200H-SimHub-Setup.exe",false,art.Concat(files).ToArray());
        var sub=Validate(files[0],true,art);
        var path=args.Length==0?null:args[0];
        ModelTest(top["Vovania.Vovania.D200H.dll"],path);
        if(RuntimeInformation.ProcessArchitecture==Architecture.X64)
            ModelTest(File.ReadAllBytes("build/D200H-SimHub-Setup.exe"),path);
        else Console.WriteLine("EXE PE metadata/resources verified. x64-only entry assembly not loaded on this CPU.");
    }
}
