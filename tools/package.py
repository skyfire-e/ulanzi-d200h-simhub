"""Package one checked edition, excluding third-party assemblies and build caches."""
from pathlib import Path
import os,hashlib,zipfile
from edition import verify
if verify("package") != "Public":
    raise SystemExit("This release requires the Public edition.")
here=Path(__file__).resolve().parents[1]
os.chdir(here)
build=Path("build")
targets=("D200H-SimHub-Setup.exe","Vovania.D200H.dll","D200H-SimHub.html")
sources=[".gitattributes",".gitignore","README.md","BUILD.md","docs/preview.html","docs/RACING.md",
    "assets/Logo.png","assets/D200H.ico","assets/manifest.xml","assets/Vovania.json","assets/known.tsv"]
for s in ["core/*.cs","views/*.cs","runtime/*.cs","setup/*.cs","plugin/*.cs","tests/*.cs","tools/*.cs","tools/*.py"]:
    sources.extend(sorted(p.as_posix() for p in Path(".").glob(s)))
def sha(name):return hashlib.sha256((build/name).read_bytes()).hexdigest()
summary="".join(sha(name)+"  "+name+"\r\n" for name in targets)
source=build/"D200H-SimHub-source.zip"
def record(z,name,content):
    item=zipfile.ZipInfo("D200H-SimHub/"+name,(2026,12,27,12,0,0))
    item.external_attr=0o100644<<16
    z.writestr(item,content,compress_type=zipfile.ZIP_DEFLATED,compresslevel=9)
with zipfile.ZipFile(source,"w") as z:
    for name in sources:
        p=Path(name)
        assert not p.is_symlink() and p.is_file()
        record(z,name,p.read_bytes())
    record(z,"CHECKSUMS.txt",summary.encode("ascii"))
with zipfile.ZipFile(source) as z:
    assert not z.testzip() and len(z.namelist())==1+len(sources)
    assert not any(n.lower().endswith((".exe",".dll",".rsp",".pdb")) for n in z.namelist())
print(summary+"Source ZIP: "+str(source.stat().st_size)+" bytes, "+str(len(sources)+1)+" entries.")
