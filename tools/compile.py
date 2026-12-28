"""Build from local SDK/reference files. No package install, restore or host execution."""
from pathlib import Path
import sys, os, subprocess, json, shutil, re
from edition import verify

here = Path(__file__).resolve().parents[1]
kit=here.parent/"simkit"
def choose(var, *options):
    p=os.environ.get(var)
    if p:return Path(p).expanduser().resolve()
    return next((d for d in options if d.is_dir()),options[0])

pf=Path(os.environ.get("ProgramFiles(x86)",r"C:\Program Files (x86)"))
installed=Path(shutil.which("dotnet") or "dotnet").resolve().parent
portable=choose("D200H_SDK",kit/"portable",installed)
netfx=choose("D200H_NET48",kit/"framework",pf/"Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8")
host=choose("SIMHUB_DIR",kit/"official",pf/"SimHub",Path(os.environ.get("ProgramFiles",r"C:\Program Files"))/"SimHub")
def newest(pattern):
    paths=list(portable.glob(pattern))
    if not paths:raise SystemExit("SDK component not found: "+str(portable/pattern))
    return max(paths,key=lambda p:[int(n) for n in re.findall(r"\d+",str(p.relative_to(portable)))])
csc=newest("sdk/*/Roslyn/bincore/csc.dll")
dotnet=portable/("dotnet.exe" if os.name=="nt" else "dotnet")
env=dict(os.environ,DOTNET_ROOT=str(portable),DOTNET_NOLOGO="1",
    DOTNET_MULTILEVEL_LOOKUP="0",DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1")
if (kit/"home").is_dir():
    env.update(DOTNET_CLI_HOME=str(kit/"home"),TMPDIR=str(kit/"temp"))
os.chdir(here)
Path("build").mkdir(exist_ok=True)
def build(target,kind,sources,extra=(),resources=(),core=False,sim=False,opts=()):
    flags=["/nologo","/nostdlib+","/optimize+","/target:"+kind,"/out:build/"+target,
        "/langversion:7.3","/utf8output","/deterministic+","/debug-","/warn:4","/warnaserror+","/codepage:65001",
        "/pathmap:"+str(here)+"=/src"]
    if core:
        netcore=newest("packs/Microsoft.NETCore.App.Ref/*/ref/net10.0")
        flags+=["/r:"+str(f) for f in sorted(netcore.glob("*.dll"))]
        cfg={"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}
        Path("build/"+target).with_suffix(".runtimeconfig.json").write_text(json.dumps(cfg))
    else:
        libs=["mscorlib","System","System.Core","System.Xml","System.Xml.Linq","System.Runtime.Serialization",
              "System.IO.Compression","System.IO.Compression.FileSystem"]+list(extra)
        for lib in libs:
            path=netfx/(lib+".dll")
            if not path.is_file():raise SystemExit("Missing .NET Framework 4.8 reference: "+str(path))
            flags.append("/r:"+str(path))
    if sim:
        sdk=host/"SimHub.Plugins.dll"
        if not sdk.is_file():raise SystemExit("Set SIMHUB_DIR to your SimHub installation folder.")
        flags+=["/r:"+str(sdk)]
    for item in resources:
        file,name=item if isinstance(item,tuple) else (item,Path(item).name)
        flags+=["/resource:"+file+",Vovania."+name]
    flags+=list(opts)
    inputs=[str(p) for src in sources for p in sorted(Path(".").glob(src))]
    if not inputs:raise ValueError("no sources")
    rsp=Path("build/"+target+".rsp")
    rsp.write_text("\n".join('"'+s+'"' for s in flags+inputs)+"\n",encoding="utf-8-sig")
    subprocess.run([str(dotnet),str(csc),"/noconfig","@"+str(rsp)],check=True,env=env)
    print("Compiled",target,Path("build/"+target).stat().st_size,flush=True)

if __name__=="__main__":
    print("Edition:", verify())
    for job in (sys.argv[1:] or ["plugin","setup","test","check"]):
        art=["assets/Vovania.json","assets/known.tsv","assets/Logo.png"]
        wpf=["PresentationCore","PresentationFramework","WindowsBase","System.Xaml","System.Drawing","System.Windows.Forms"]
        if job=="meta":
            build("Api.dll","exe",["setup/SetupSdk.cs","tools/Api.cs"],core=True)
        elif job=="test":
            build("PortableTests.dll","exe",["core/*.cs","setup/SetupSdk.cs","setup/SetupDraft.cs","tests/*.cs"],core=True,resources=art)
        elif job=="check":
            build("InspectRelease.dll","exe",["tools/InspectRelease.cs"],core=True)
        elif job=="windows":
            build("WindowsSmoke.exe","exe",["core/*.cs","views/*.cs","runtime/WindowsActions.cs",
                "plugin/Editor.cs","plugin/KeyEditor.cs","setup/SetupWindow.cs","setup/SetupDraft.cs","setup/SetupInstall.cs","setup/SetupSdk.cs",
                "tools/WindowsSmoke.cs"],wpf,resources=art,opts=["/platform:x64","/win32manifest:assets/manifest.xml"])
        elif job=="plugin":
            build("Vovania.D200H.dll","library",["core/*.cs","runtime/*.cs","views/*.cs","plugin/*.cs"],wpf,
                resources=art,sim=True,opts=["/platform:anycpu"])
        elif job=="setup":
            verify("setup")
            build("D200H-SimHub-Setup.exe","winexe",["core/*.cs","views/*.cs","setup/Setup*.cs"],
                wpf,resources=art+["build/Vovania.D200H.dll"],
                opts=["/platform:x64","/win32icon:assets/D200H.ico","/win32manifest:assets/manifest.xml"])
        else: raise ValueError(job)
