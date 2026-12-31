"""Create an offline, read-only view of the three USB packets produced by the actual plugin."""
from pathlib import Path, PureWindowsPath
import base64, json, zipfile, re, hashlib, os
os.chdir(Path(__file__).resolve().parents[1])
def b64(data):return base64.b64encode(data).decode("ascii")
def dump(data):return json.dumps(data,ensure_ascii=False,separators=(",",":")).replace("<","\\u003c")

doc=json.loads(Path("build/Display-layout.json").read_text(encoding="utf-8"))
gearbox=json.loads(Path("build/Display-gearbox.json").read_text(encoding="utf-8"))
ids=[p["id"] for p in doc["pages"]]
pages=[]
apps=[]
for number,page in enumerate(doc["pages"],1):
    keys=[]
    with zipfile.ZipFile("build/Display-"+str(number)+".zip") as z:
        assert not z.testzip()
        raw=json.loads(z.read("manifest.json"))
        for index,button in enumerate(page["keys"]):
            address=f"{index%5}_{index//5}"
            item={}
            view=raw[address]["ViewParam"][0]
            data=z.read(view["Icon"])
            if button.get("icon"):
                item["image"]=b64(data)
                assert item["image"]==button["icon"]
            if view["Text"]:item["title"]=view["Text"]
            steps=button.get("steps") or []
            if len(steps)>1:
                assert button["label"]=="Fire Up" and len(steps)==9
                item["hint"]="Fire Up"
                for cmd in steps:
                    if cmd["kind"]=="app":
                        exe=PureWindowsPath(cmd["value"] or cmd["suggestedExe"]).stem
                        hub=exe=="SimHubWPF"
                        apps.append(dict(name="SimHub" if hub else exe,icon=cmd["badge"],hub=hub))
                    else:assert cmd["kind"]=="wait" and cmd["value"]=="200"
            elif steps:
                s=steps[0]
                if s["kind"]=="keys":
                    item["hint"]=s["value"]
                    if s.get("holdWhilePressed"):
                        item["timing"]="Hold while pressed · release the button to let go"
                    elif s.get("pressMs")==20:
                        item["timing"]="Fast tap · 20 ms down, 10 ms gap"
                    if number==3:
                        assert s["value"]=="Shift+F"+str(index+1)
                        item["gearbox"]=gearbox[index]
                elif s["kind"]=="app":item["hint"]=PureWindowsPath(s["value"] or s["suggestedExe"]).name
                elif s["kind"]=="page":
                    item["target"]=ids.index(s["value"])+1
                    item["hint"]="Page "+str(item["target"])
                else:raise SystemExit(s["kind"])
            keys.append(item)
    pages.append(dict(keys=keys,mini=page["mini"],wide=ids.index(page["widePage"])))
assert len(apps)==5 and apps[-1]["hub"]
assert pages[0]["keys"][9]["target"]==3 and pages[2]["keys"][10]["target"]==1
assert [p["wide"] for p in pages]==[1,0,0]
page=Path("docs/preview.html").read_text(encoding="utf-8").replace("__ARTWORK__",dump(pages)).replace("__APPS__",dump(apps))
page=page.replace("__LOGO__",b64(Path("assets/Logo.png").read_bytes()))
script=re.search(r"<script>([\s\S]+?)</script>",page).group(1).encode("utf-8")
page=page.replace("__SCRIPT_HASH__",b64(hashlib.sha256(script).digest()))
assert not re.search(r":/|APPDATA|Users\\\\|SimHubWPF\.exe|/api/|__ARTWORK__|__APPS__",page)
target=Path("build/D200H-SimHub.html")
target.write_bytes(page.encode("utf-8"))
print(target, target.stat().st_size)
